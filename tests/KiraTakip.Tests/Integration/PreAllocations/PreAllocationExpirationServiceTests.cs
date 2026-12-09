using KiraTakip.Data;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Spaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.PreAllocations;

[Collection("Database collection")]
public class PreAllocationExpirationServiceTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly PreAllocationTestContext _t;
    private readonly MutableTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly IBusinessClock _clock;

    public PreAllocationExpirationServiceTests(DatabaseFixture fixture)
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

    private PreAllocationExpirationService CreateService()
        => new(new PreAllocationRepository(_ctx, TestBusinessClock.Create()), new SpaceLockRepository(_ctx), _clock);

    private async Task<(int SpaceId, int TenantId)> NewSpaceAndTenantAsync()
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        return (space, (await _t.NewTenantAsync()).Id);
    }

    private Task<PreAllocation> SeedAsync(int spaceId, int tenantId, int holdMinutes, PreAllocationStatus status = PreAllocationStatus.Active)
        => _t.AddAsync(spaceId, tenantId, _clock.Now.AddMinutes(holdMinutes), status);

    private Task<PreAllocation> LoadAsync(int id)
        => _ctx.PreAllocations.AsNoTracking().SingleAsync(p => p.Id == id);

    [Fact]
    public async Task FindCandidates_ReturnsOnlyActiveWithElapsedHold()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        var elapsed = await SeedAsync(space, tenant, holdMinutes: 10);
        var future = await SeedAsync(space, tenant, holdMinutes: 60);
        var cancelled = await SeedAsync(space, tenant, holdMinutes: 10, PreAllocationStatus.Cancelled);

        var before = await CreateService().FindCandidatesAsync(new FindPreAllocationExpirationCandidatesInput(1000));
        _time.Advance(TimeSpan.FromMinutes(10));
        var after = await CreateService().FindCandidatesAsync(new FindPreAllocationExpirationCandidatesInput(1000));

        Assert.DoesNotContain(elapsed.Id, before);
        Assert.Contains(elapsed.Id, after);
        Assert.DoesNotContain(future.Id, after);
        Assert.DoesNotContain(cancelled.Id, after);
    }

    [Fact]
    public async Task FindCandidates_RespectsBatchSizeAndRejectsNonPositive()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        for (var i = 0; i < 3; i++)
            await SeedAsync(space, tenant, holdMinutes: -5 - i);

        Assert.Equal(2, (await CreateService().FindCandidatesAsync(new FindPreAllocationExpirationCandidatesInput(2))).Count);
        await AssertBusinessErrorAsync(
            () => CreateService().FindCandidatesAsync(new FindPreAllocationExpirationCandidatesInput(0)), "PreAllocation.ExpirationInvalidBatchSize");
    }

    [Fact]
    public async Task Expire_ElapsedActive_BecomesExpired()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        var item = await SeedAsync(space, tenant, holdMinutes: 10);
        _time.Advance(TimeSpan.FromMinutes(10));

        Assert.True(await CreateService().ExpireAsync(new ExpirePreAllocationInput(item.Id)));

        var saved = await LoadAsync(item.Id);
        Assert.Equal(PreAllocationStatus.Expired, saved.Status);
        Assert.Equal("Süre doldu", saved.StatusReason);
        Assert.Equal(_clock.Now, saved.StatusChangedAt);
        Assert.Null(saved.StatusChangedBy);
    }

    [Fact]
    public async Task Expire_HoldNotYetElapsed_ReturnsFalse()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        var item = await SeedAsync(space, tenant, holdMinutes: 10);

        Assert.False(await CreateService().ExpireAsync(new ExpirePreAllocationInput(item.Id)));
        Assert.Equal(PreAllocationStatus.Active, (await LoadAsync(item.Id)).Status);
    }

    [Fact]
    public async Task Expire_CancelledAfterCandidateSelection_ReturnsFalseAndKeepsStatus()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        var item = await SeedAsync(space, tenant, holdMinutes: -5);
        var service = CreateService();
        var candidates = await service.FindCandidatesAsync(new FindPreAllocationExpirationCandidatesInput(1000));
        Assert.Contains(item.Id, candidates);

        await new PreAllocationRepository(_ctx, TestBusinessClock.Create()).TryChangeStatusAsync(
            [item.Id], PreAllocationStatus.Cancelled, null, "Elle iptal", _clock.Now, "user");

        Assert.False(await service.ExpireAsync(new ExpirePreAllocationInput(item.Id)));
        var saved = await LoadAsync(item.Id);
        Assert.Equal(PreAllocationStatus.Cancelled, saved.Status);
        Assert.Equal("Elle iptal", saved.StatusReason);
    }

    [Fact]
    public async Task Expire_ExtendedAfterCandidateSelection_ReturnsFalse()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        var item = await SeedAsync(space, tenant, holdMinutes: -5);
        var newHold = _clock.Now.AddDays(1);

        await _ctx.PreAllocations.Where(p => p.Id == item.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.HoldUntil, newHold));

        Assert.False(await CreateService().ExpireAsync(new ExpirePreAllocationInput(item.Id)));
        Assert.Equal(PreAllocationStatus.Active, (await LoadAsync(item.Id)).Status);
    }

    [Fact]
    public async Task Expire_MissingOrInvalidId_ReturnsFalseOrRejects()
    {
        Assert.False(await CreateService().ExpireAsync(new ExpirePreAllocationInput(int.MaxValue)));
        await AssertBusinessErrorAsync(() => CreateService().ExpireAsync(new ExpirePreAllocationInput(0)), "PreAllocation.ExpirationInvalidId");
    }

    [Fact]
    public void ExpirationService_DoesNotDependOnScopeReader()
    {
        var parameters = typeof(PreAllocationExpirationService).GetConstructors().Single().GetParameters();

        Assert.DoesNotContain(parameters, p => p.ParameterType == typeof(KiraTakip.Services.Interfaces.Identity.IPermissionScopeReader));
    }
}
