using KiraTakip.Data;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.PreAllocations;

[Collection("Database collection")]
public class PreAllocationSpaceServiceTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly PreAllocationTestContext _t;
    private readonly DateTime _now = TestBusinessClock.Create().Now;

    public PreAllocationSpaceServiceTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _t = new PreAllocationTestContext(_ctx);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private async Task<(int SpaceId, int TenantId)> NewSpaceAndTenantAsync()
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        return (space, (await _t.NewTenantAsync()).Id);
    }

    private Task<Space> LoadAsync(int id) => _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id);

    [Fact]
    public async Task Deactivate_WithActivePreAllocation_IsRejected()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        await _t.AddAsync(space, tenant, _now.AddDays(1));

        await AssertBusinessErrorAsync(
            () => _t.Services.Spaces.DeactivateAsync(new DeactivateSpaceInput(space)), "Space.DeactivateWithOpenRecords");
    }

    [Fact]
    public async Task UsageChange_WithActivePreAllocation_IsRejected()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        await _t.AddAsync(space, tenant, _now.AddDays(1));

        await AssertBusinessErrorAsync(
            async () => await _t.Services.Spaces.UpdateAsync(
                Update(await LoadAsync(space)) with { Usage = SpaceUsage.NotRentable }),
            "Space.UsageChangeWithOpenRecords");
    }

    [Fact]
    public async Task Deactivate_WithExpiredPreAllocation_IsAllowed()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        await _t.AddAsync(space, tenant, _now.AddMinutes(-1));

        await _t.Services.Spaces.DeactivateAsync(new DeactivateSpaceInput(space));

        Assert.False((await LoadAsync(space)).IsActive);
    }

    [Fact]
    public async Task UsageChange_WithExpiredPreAllocation_IsAllowed()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        await _t.AddAsync(space, tenant, _now.AddMinutes(-1));

        await _t.Services.Spaces.UpdateAsync(Update(await LoadAsync(space)) with { Usage = SpaceUsage.NotRentable });

        Assert.Equal(SpaceUsage.NotRentable, (await LoadAsync(space)).Usage);
    }

    [Theory]
    [InlineData(PreAllocationStatus.Expired)]
    [InlineData(PreAllocationStatus.Removed)]
    [InlineData(PreAllocationStatus.Cancelled)]
    public async Task Delete_WithPreAllocationHistory_IsRejected(PreAllocationStatus status)
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        await _t.AddAsync(space, tenant, _now.AddMinutes(-1), status);

        await AssertBusinessErrorAsync(() => _t.Services.Spaces.DeleteAsync(new DeleteSpaceInput(space)), "Space.DeleteWithHistory");
    }

    [Fact]
    public async Task Delete_WithActivePreAllocation_IsRejectedAsOpenRecord()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        await _t.AddAsync(space, tenant, _now.AddDays(1));

        await AssertBusinessErrorAsync(() => _t.Services.Spaces.DeleteAsync(new DeleteSpaceInput(space)), "Space.DeleteWithOpenRecords");
    }

    [Fact]
    public async Task Delete_IgnoresSoftDeletedPreAllocation()
    {
        var (space, tenant) = await NewSpaceAndTenantAsync();
        var item = await _t.AddAsync(space, tenant, _now.AddMinutes(-1), PreAllocationStatus.Expired);
        item.IsDeleted = true;
        await _ctx.SaveChangesAsync();

        await _t.Services.Spaces.DeleteAsync(new DeleteSpaceInput(space));

        Assert.True((await _ctx.Spaces.IgnoreQueryFilters().SingleAsync(s => s.Id == space)).IsDeleted);
    }
}
