using KiraTakip.Data;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Spaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests.Integration.PreAllocations;

[Collection("Database collection")]
public class PreAllocationRepositoryTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly PreAllocationTestContext _t;
    private readonly PreAllocationRepository _repo;

    public PreAllocationRepositoryTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _t = new PreAllocationTestContext(_ctx);
        _repo = new PreAllocationRepository(_ctx, TestBusinessClock.Create());
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private async Task<string> PathOfAsync(int spaceId)
        => (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == spaceId)).Path;

    [Fact]
    public async Task GetActiveByTenants_ExcludesExpiredBoundaryOtherStatusAndOtherTenant()
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        var tenant = await _t.NewTenantAsync();
        var other = await _t.NewTenantAsync();
        var active = await _t.AddAsync(space, tenant.Id, Now.AddSeconds(1));
        var boundary = await _t.AddAsync(space, tenant.Id, Now);
        var removed = await _t.AddAsync(space, tenant.Id, Now.AddDays(1), PreAllocationStatus.Removed);
        var foreign = await _t.AddAsync(space, other.Id, Now.AddDays(1));

        var result = await _repo.GetActiveByTenantsAsync([tenant.Id], Now);

        var item = Assert.Single(result);
        Assert.Equal(active.Id, item.Id);
        Assert.Equal(await PathOfAsync(space), item.Space.Path);
        Assert.DoesNotContain(result, p => p.Id == boundary.Id || p.Id == removed.Id || p.Id == foreign.Id);
    }

    [Fact]
    public async Task GetActiveOverlapping_MatchesSelfAncestorAndDescendantButNotSibling()
    {
        var typeId = await _t.NewTypeAsync();
        var root = await _t.NewRootAsync(typeId);
        var child = await _t.NewChildAsync(root, typeId);
        var grandChild = await _t.NewChildAsync(child, typeId);
        var sibling = await _t.NewChildAsync(root, typeId);
        var tenant = await _t.NewTenantAsync();
        var onChild = await _t.AddAsync(child,tenant.Id, Now.AddDays(1));
        var from = new DateTime(2026, 12, 15);
        var to = new DateTime(2026, 12, 16);

        async Task<bool> MatchesAsync(int querySpaceId)
        {
            var records = await _repo.GetActiveOverlappingAsync([await PathOfAsync(querySpaceId)], from, to, Now);
            return records.Any(r => r.Id == onChild.Id);
        }

        Assert.True(await MatchesAsync(child));
        Assert.True(await MatchesAsync(root));
        Assert.True(await MatchesAsync(grandChild));
        Assert.False(await MatchesAsync(sibling));

        var record = Assert.Single(
            await _repo.GetActiveOverlappingAsync([await PathOfAsync(child)], from, to, Now),
            r => r.Id == onChild.Id);
        Assert.Equal(child, record.SpaceId);
        Assert.Equal(await PathOfAsync(child), record.SpacePath);
        Assert.Equal(tenant.Id, record.TenantId);
        Assert.Equal(onChild.StartDate, record.From);
        Assert.Equal(onChild.EndDate, record.To);
    }

    [Fact]
    public async Task GetActiveOverlapping_DoesNotMatchNumericPrefixPath()
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        var tenant = await _t.NewTenantAsync();
        var item = await _t.AddAsync(space, tenant.Id, Now.AddDays(1));

        var records = await _repo.GetActiveOverlappingAsync(
            [$"/{space}0/"], new DateTime(2026, 12, 15), new DateTime(2026, 12, 16), Now);

        Assert.DoesNotContain(records, r => r.Id == item.Id);
    }

    [Theory]
    [InlineData(2026, 12, 20, 2026, 12, 25, true)]
    [InlineData(2026, 12, 1, 2026, 12, 10, true)]
    [InlineData(2026, 12, 21, 2026, 12, 25, false)]
    [InlineData(2026, 12, 1, 2026, 12, 9, false)]
    public async Task GetActiveOverlapping_DateEndpointsAreInclusive(
        int fromYear, int fromMonth, int fromDay, int toYear, int toMonth, int toDay, bool expected)
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        var tenant = await _t.NewTenantAsync();
        var item = await _t.AddAsync(space, tenant.Id, Now.AddDays(1));

        var records = await _repo.GetActiveOverlappingAsync(
            [await PathOfAsync(space)],
            new DateTime(fromYear, fromMonth, fromDay, 15, 30, 0),
            new DateTime(toYear, toMonth, toDay),
            Now);

        Assert.Equal(expected, records.Any(r => r.Id == item.Id));
    }

    [Fact]
    public async Task GetActiveOverlapping_ExcludesExpiredBoundaryAndInactiveStatus()
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        var tenant = await _t.NewTenantAsync();
        var boundary = await _t.AddAsync(space, tenant.Id, Now);
        var cancelled = await _t.AddAsync(space, tenant.Id, Now.AddDays(1), PreAllocationStatus.Cancelled);

        var records = await _repo.GetActiveOverlappingAsync(
            [await PathOfAsync(space)], new DateTime(2026, 12, 10), new DateTime(2026, 12, 20), Now);

        Assert.DoesNotContain(records, r => r.Id == boundary.Id || r.Id == cancelled.Id);
    }

    [Fact]
    public async Task TryChangeStatus_IsConditionalOnActiveAndNotDeleted()
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        var tenant = await _t.NewTenantAsync();
        var first = await _t.AddAsync(space, tenant.Id, Now.AddDays(1));
        var second = await _t.AddAsync(space, tenant.Id, Now.AddDays(1));
        var alreadyRemoved = await _t.AddAsync(space, tenant.Id, Now.AddDays(1), PreAllocationStatus.Removed);
        var deleted = await _t.AddAsync(space, tenant.Id, Now.AddDays(1));
        deleted.IsDeleted = true;
        await _ctx.SaveChangesAsync();
        var ids = new[] { first.Id, second.Id, alreadyRemoved.Id, deleted.Id };

        var changedAt = new DateTime(2026, 12, 2, 9, 0, 0);
        var affected = await _repo.TryChangeStatusAsync(ids, PreAllocationStatus.Cancelled, null, "neden", changedAt, "u1");
        var again = await _repo.TryChangeStatusAsync(ids, PreAllocationStatus.Cancelled, null, "neden", changedAt, "u1");

        Assert.Equal(2, affected);
        Assert.Equal(0, again);
        var stored = await _ctx.PreAllocations.IgnoreQueryFilters().AsNoTracking()
            .Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        Assert.Equal(PreAllocationStatus.Cancelled, stored[first.Id].Status);
        Assert.Equal("neden", stored[first.Id].StatusReason);
        Assert.Equal(changedAt, stored[first.Id].StatusChangedAt);
        Assert.Equal("u1", stored[first.Id].StatusChangedBy);
        Assert.Equal("u1", stored[first.Id].UpdatedBy);
        Assert.NotNull(stored[first.Id].UpdatedAt);
        Assert.Equal(PreAllocationStatus.Removed, stored[alreadyRemoved.Id].Status);
        Assert.Equal(PreAllocationStatus.Active, stored[deleted.Id].Status);
    }

    [Fact]
    public async Task TryChangeStatus_ConvertedStoresLease()
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        var tenant = await _t.NewTenantAsync();
        var lease = await _t.NewLeaseAsync(tenant.Id);
        var item = await _t.AddAsync(space, tenant.Id, Now.AddDays(1));

        var affected = await _repo.TryChangeStatusAsync(
            [item.Id], PreAllocationStatus.Converted, lease.Id, null, Now, null);

        Assert.Equal(1, affected);
        var stored = await _ctx.PreAllocations.AsNoTracking().SingleAsync(p => p.Id == item.Id);
        Assert.Equal(PreAllocationStatus.Converted, stored.Status);
        Assert.Equal(lease.Id, stored.LeaseId);
        Assert.Equal("system", stored.UpdatedBy);
    }

    [Fact]
    public async Task GetExpiredCandidateIds_ReturnsActiveWithHoldUntilAtOrBeforeNow()
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        var tenant = await _t.NewTenantAsync();
        var past = await _t.AddAsync(space, tenant.Id, Now.AddHours(-1));
        var boundary = await _t.AddAsync(space, tenant.Id, Now);
        var future = await _t.AddAsync(space, tenant.Id, Now.AddSeconds(1));
        var expiredAlready = await _t.AddAsync(space, tenant.Id, Now.AddHours(-1), PreAllocationStatus.Expired);

        var ids = await _repo.GetExpiredCandidateIdsAsync(Now, int.MaxValue);

        Assert.Contains(past.Id, ids);
        Assert.Contains(boundary.Id, ids);
        Assert.DoesNotContain(future.Id, ids);
        Assert.DoesNotContain(expiredAlready.Id, ids);
        Assert.Single(await _repo.GetExpiredCandidateIdsAsync(Now, 1));
    }

    [Fact]
    public async Task Check_ConvertedWithoutLease_IsRejected()
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        var tenant = await _t.NewTenantAsync();

        var ex = await Assert.ThrowsAsync<DbUpdateException>(
            () => _t.AddAsync(space, tenant.Id, Now.AddDays(1), PreAllocationStatus.Converted));

        Assert.Contains("CK_OnTahsisler_Sozlesme", ex.InnerException!.Message);
    }

    [Fact]
    public async Task Check_StartAfterEnd_IsRejected()
    {
        var typeId = await _t.NewTypeAsync();
        var space = await _t.NewRootAsync(typeId);
        var tenant = await _t.NewTenantAsync();

        var ex = await Assert.ThrowsAsync<DbUpdateException>(
            () => _t.AddAsync(space, tenant.Id, Now.AddDays(1), start: new DateTime(2026, 12, 21), end: new DateTime(2026, 12, 20)));

        Assert.Contains("CK_OnTahsisler_Sira", ex.InnerException!.Message);
    }
}
