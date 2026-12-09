using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Leases;
using KiraTakip.Tests.Integration.PreAllocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.PreAllocations.AcceptanceKit;

namespace KiraTakip.Tests;

/// <summary>
/// Q7a: doluluk çakışmaları (sözleşme/ön tahsis, ata/torun, sayısal önek), Ended/Terminated aralıkları, grup K65.
/// Grup K24/K45 LeasePreAllocationDraftTests.CreateGroup_* testleriyle kapsanır.
/// </summary>
[Collection("Database collection")]
public class LeaseOccupancyAcceptanceTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public LeaseOccupancyAcceptanceTests(DatabaseFixture fixture)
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

    private Task<AcceptanceKit> KitAsync() => AcceptanceKit.CreateAsync(_ctx);

    private static (Space Held, Space Target) Pair(string relation, Space root, Space child)
        => relation switch
        {
            "self" => (child, child),
            "ancestor" => (root, child),
            _ => (child, root)
        };

    [Theory]
    [InlineData("self")]
    [InlineData("ancestor")]
    [InlineData("descendant")]
    public async Task LeaseVsLease_RelatedSpaces_Conflict(string relation)
    {
        var k = await KitAsync();
        var root = await k.RootAsync();
        var child = await k.ChildAsync(root);
        var (held, target) = Pair(relation, root, child);
        var tenant1 = await k.Pre.NewTenantAsync();
        var tenant2 = await k.Pre.NewTenantAsync();
        await k.DraftAsync(tenant1.Id, [held.Id]);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => k.DraftAsync(tenant2.Id, [target.Id]));

        Assert.Equal(LeaseErrorCodes.SpaceOccupied, ex.Code);
    }

    [Theory]
    [InlineData("self")]
    [InlineData("ancestor")]
    [InlineData("descendant")]
    public async Task LeaseThenPreAllocation_RelatedSpaces_Conflict(string relation)
    {
        var k = await KitAsync();
        var root = await k.RootAsync();
        var child = await k.ChildAsync(root);
        var (held, target) = Pair(relation, root, child);
        var tenant1 = await k.Pre.NewTenantAsync();
        var tenant2 = await k.Pre.NewTenantAsync();
        await k.DraftAsync(tenant1.Id, [held.Id]);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => k.CreatePreAsync(target.Id, tenant2.Id));

        Assert.Equal("PreAllocation.BlockedByLease", ex.Code);
    }

    [Theory]
    [InlineData("self")]
    [InlineData("ancestor")]
    [InlineData("descendant")]
    public async Task PreAllocationThenLease_RelatedSpaces_Conflict(string relation)
    {
        var k = await KitAsync();
        var root = await k.RootAsync();
        var child = await k.ChildAsync(root);
        var (held, target) = Pair(relation, root, child);
        var tenant1 = await k.Pre.NewTenantAsync();
        var tenant2 = await k.Pre.NewTenantAsync();
        await k.CreatePreAsync(held.Id, tenant1.Id);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => k.DraftAsync(tenant2.Id, [target.Id]));

        Assert.Equal(LeaseErrorCodes.SpaceOccupied, ex.Code);
    }

    [Theory]
    [InlineData("self")]
    [InlineData("ancestor")]
    [InlineData("descendant")]
    public async Task PreAllocationVsPreAllocation_RelatedSpaces_Conflict(string relation)
    {
        var k = await KitAsync();
        var root = await k.RootAsync();
        var child = await k.ChildAsync(root);
        var (held, target) = Pair(relation, root, child);
        var tenant1 = await k.Pre.NewTenantAsync();
        var tenant2 = await k.Pre.NewTenantAsync();
        await k.CreatePreAsync(held.Id, tenant1.Id);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => k.CreatePreAsync(target.Id, tenant2.Id));

        Assert.Equal("PreAllocation.BlockedByPreAllocation", ex.Code);
    }

    [Fact]
    public async Task SiblingSpaces_DoNotConflict_InAnyCombination()
    {
        var k = await KitAsync();
        var root = await k.RootAsync();
        var a = await k.ChildAsync(root);
        var b = await k.ChildAsync(root);
        var c = await k.ChildAsync(root);
        var d = await k.ChildAsync(root);
        var tenant1 = await k.Pre.NewTenantAsync();
        var tenant2 = await k.Pre.NewTenantAsync();

        await k.DraftAsync(tenant1.Id, [a.Id]);
        var lease = await k.DraftAsync(tenant2.Id, [b.Id]);
        var pre = await k.CreatePreAsync(c.Id, tenant1.Id);
        var pre2 = await k.CreatePreAsync(d.Id, tenant2.Id);

        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.NotEqual(pre, pre2);
    }

    [Fact]
    public async Task NumericPrefixPath_DoesNotCauseConflict()
    {
        var k = await KitAsync();
        var leased = await k.RootAsync();
        var prefixLookalike = await k.RootAsync();
        var preHeld = await k.RootAsync();
        var leaseLookalike = await k.RootAsync();
        await k.MakeLookalikeAsync(prefixLookalike.Id, leased.Id);
        await k.MakeLookalikeAsync(leaseLookalike.Id, preHeld.Id);
        var tenant1 = await k.Pre.NewTenantAsync();
        var tenant2 = await k.Pre.NewTenantAsync();
        var tenant3 = await k.Pre.NewTenantAsync();
        await k.DraftAsync(tenant1.Id, [leased.Id]);
        await k.CreatePreAsync(preHeld.Id, tenant3.Id);

        var preOnLookalike = await k.CreatePreAsync(prefixLookalike.Id, tenant2.Id);
        var leaseOnLookalike = await k.DraftAsync((await k.Pre.NewTenantAsync()).Id, [leaseLookalike.Id]);

        Assert.True(preOnLookalike > 0);
        Assert.Equal(LeaseStatus.Draft, leaseOnLookalike.Status);
        var tree = await k.TreeAsync(prefixLookalike.Id);
        // Kendi ön tahsisi var → PreAllocated; benzer yollu kökteki sözleşme sızsaydı Occupied olurdu.
        Assert.Equal(LeaseSpaceNodeState.PreAllocated, tree.Single(n => n.Id == prefixLookalike.Id).State);
    }

    [Fact]
    public async Task NumericPrefixPath_ReverseDirection_ShortPathIsNotBlockedByLongerLookalikes()
    {
        var k = await KitAsync();
        var shortRoot = await k.RootAsync();
        var leasedLong = await k.RootAsync();
        var preHeldLong = await k.RootAsync();
        await k.MakeLookalikeAsync(leasedLong.Id, shortRoot.Id);
        await k.MakeLookalikeAsync(preHeldLong.Id, shortRoot.Id, "00");
        var tenant1 = await k.Pre.NewTenantAsync();
        var tenant2 = await k.Pre.NewTenantAsync();
        var tenant3 = await k.Pre.NewTenantAsync();
        await k.DraftAsync(tenant1.Id, [leasedLong.Id]);
        await k.CreatePreAsync(preHeldLong.Id, tenant3.Id);

        var tree = await k.TreeAsync(shortRoot.Id);
        var pre = await k.CreatePreAsync(shortRoot.Id, tenant2.Id);
        var lease = await k.DraftAsync(tenant2.Id, [shortRoot.Id]);

        Assert.Equal(LeaseSpaceNodeState.Selectable, tree.Single(n => n.Id == shortRoot.Id).State);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.Equal(PreAllocationStatus.Converted, (await k.LoadPreAsync(pre)).Status);
    }

    [Fact]
    public async Task EndedAndTerminatedLeases_HoldTheirRanges_InclusiveOfEndDay()
    {
        var k = await KitAsync();
        var ended = await k.RootAsync();
        var terminated = await k.RootAsync();
        var tenant = await k.Pre.NewTenantAsync();
        var jun30 = new DateTime(2030, 6, 30);
        var jul1 = new DateTime(2030, 7, 1);
        await k.AddLeaseAsync(ended, tenant.Id, LeaseStatus.Ended, Start, jun30);
        await k.AddLeaseAsync(terminated, tenant.Id, LeaseStatus.Terminated, Start, End, jun30);

        foreach (var space in new[] { ended, terminated })
        {
            var onLastDay = await k.TreeAsync(space.Id, jun30, End);
            var dayAfter = await k.TreeAsync(space.Id, jul1, End);
            Assert.Equal(LeaseSpaceNodeState.Occupied, onLastDay.Single().State);
            Assert.Equal(LeaseSpaceNodeState.Selectable, dayAfter.Single().State);

            var otherTenant = await k.Pre.NewTenantAsync();
            var blockedPre = await Assert.ThrowsAnyAsync<BusinessException>(() =>
                k.CreatePreAsync(space.Id, otherTenant.Id, jun30, End));
            Assert.Equal("PreAllocation.BlockedByLease", blockedPre.Code);
            var blockedLease = await Assert.ThrowsAnyAsync<BusinessException>(() =>
                k.DraftAsync(otherTenant.Id, [space.Id], start: jun30));
            Assert.Equal(LeaseErrorCodes.SpaceOccupied, blockedLease.Code);

            var freePre = await k.CreatePreAsync(space.Id, otherTenant.Id, jul1, End);
            await k.PreService().CancelAsync(new CancelPreAllocationInput(freePre, null));
            var free = await k.DraftAsync((await k.Pre.NewTenantAsync()).Id, [space.Id], start: jul1);
            Assert.Equal(LeaseStatus.Draft, free.Status);
        }
    }

    [Fact]
    public async Task Group_OutOfScopePreAllocationRemoval_BlocksDraftAndKeepsPreAllocation()
    {
        var harness = new LeaseServiceTestHarness(_ctx);
        var seed = await harness.SeedAsync(area: 60);
        var tenantB = await harness.AddTenantAsync($"b{seed.Suffix}");
        var inScopeOther = await harness.AddSpaceAsync(seed, 30);
        var outOfScope = await harness.AddSpaceAsync(seed, 20);
        var groupSpace = await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == seed.SpaceId);
        foreach (var tenantId in new[] { seed.TenantId, tenantB })
            _ctx.Leases.Add(new Lease
            {
                LeaseNo = $"T-{Guid.NewGuid():N}"[..20],
                TenantId = tenantId,
                Status = LeaseStatus.Ended,
                StartDate = new DateTime(2020, 1, 1),
                EndDate = new DateTime(2020, 12, 31),
                Areas = [new LeaseArea { SpaceId = inScopeOther.Id, RentedArea = 5m, SnapshotPath = inScopeOther.Path }]
            });
        await _ctx.SaveChangesAsync();
        var pre = new PreAllocationTestContext(_ctx);
        var item = await pre.AddAsync(outOfScope.Id, seed.TenantId, DateTime.UtcNow.AddDays(30));
        var scoped = new LeaseServiceTestHarness(_ctx, TestScopes.For(groupSpace.Path, inScopeOther.Path));

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            scoped.CreateGroupService(seed.ApplicantId).CreateGroupAsync(new CreateLeaseGroupInput(
                seed.SpaceId,
                Start,
                End,
                DueDateRuleType.FixedDayOfMonth,
                10,
                "Grup",
                false,
                [
                    new LeaseGroupMemberInput(null, seed.TenantId, 30, harness.Rates(seed)),
                    new LeaseGroupMemberInput(null, tenantB, 30, harness.Rates(seed))
                ],
                seed.ApplicantId,
                [item.Id],
                true)));

        Assert.Equal(LeaseErrorCodes.PreAllocationOutOfScope, ex.Code);
        Assert.Equal(
            PreAllocationStatus.Active,
            (await _ctx.PreAllocations.AsNoTracking().SingleAsync(p => p.Id == item.Id)).Status);
        Assert.False(await _ctx.LeaseGroups.AsNoTracking().AnyAsync(g => g.SpaceId == seed.SpaceId));
    }
}
