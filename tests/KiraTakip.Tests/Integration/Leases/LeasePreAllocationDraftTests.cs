using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Leases;
using KiraTakip.Tests.Integration.PreAllocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class LeasePreAllocationDraftTests : IDisposable
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 6, 30);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly LeaseServiceTestHarness _harness;
    private readonly PreAllocationTestContext _pre;

    public LeasePreAllocationDraftTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
        _harness = new LeaseServiceTestHarness(_context);
        _pre = new PreAllocationTestContext(_context);
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    private static DateTime Hold => DateTime.UtcNow.AddDays(30);

    [Fact]
    public async Task CreateDraft_ShouldConvertIntersectingPreAllocationOnOwnSpace()
    {
        var seed = await _harness.SeedAsync();
        var pre = await _pre.AddAsync(
            seed.SpaceId, seed.TenantId, Hold, start: new DateTime(2030, 3, 1), end: new DateTime(2030, 3, 31));

        var lease = await CreateDraftAsync(seed, [seed.SpaceId]);

        var stored = await LoadAsync(pre.Id);
        Assert.Equal(PreAllocationStatus.Converted, stored.Status);
        Assert.Equal(lease.Id, stored.LeaseId);
    }

    [Fact]
    public async Task CreateDraft_ShouldLeaveNonIntersectingPreAllocationOnOwnSpaceActive()
    {
        var seed = await _harness.SeedAsync();
        var pre = await _pre.AddAsync(
            seed.SpaceId, seed.TenantId, Hold, start: new DateTime(2030, 9, 1), end: new DateTime(2030, 9, 30));

        var lease = await CreateDraftAsync(seed, [seed.SpaceId]);

        var stored = await LoadAsync(pre.Id);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.Equal(PreAllocationStatus.Active, stored.Status);
        Assert.Null(stored.LeaseId);
    }

    [Fact]
    public async Task CreateDraft_ShouldRemoveConfirmedPreAllocationOnOtherSpace()
    {
        var seed = await _harness.SeedAsync();
        var other = await _harness.AddSpaceAsync(seed, 30);
        var pre = await _pre.AddAsync(other.Id, seed.TenantId, Hold);

        var lease = await CreateDraftAsync(seed, [seed.SpaceId], shown: [pre.Id], confirm: true);

        var stored = await LoadAsync(pre.Id);
        Assert.Equal(PreAllocationStatus.Removed, stored.Status);
        Assert.Equal($"Başka alan için taslak: {lease.LeaseNo}", stored.StatusReason);
        Assert.Null(stored.LeaseId);
    }

    [Fact]
    public async Task CreateDraft_ShouldRemoveAncestorAndDescendantPreAllocationsOfSameTenant()
    {
        var seed = await _harness.SeedAsync();
        var parent = await SpaceTestSeed.AddRootAsync(_context, $"Üst {seed.Suffix}");
        var child = await SpaceTestSeed.AddChildAsync(_context, parent, $"Alt {seed.Suffix}");
        var grandChild = await SpaceTestSeed.AddChildAsync(_context, child, $"Torun {seed.Suffix}");
        var onParent = await _pre.AddAsync(parent.Id, seed.TenantId, Hold);
        var onGrandChild = await _pre.AddAsync(grandChild.Id, seed.TenantId, Hold);

        await CreateDraftAsync(seed, [child.Id], shown: [onParent.Id, onGrandChild.Id], confirm: true);

        Assert.Equal(PreAllocationStatus.Removed, (await LoadAsync(onParent.Id)).Status);
        Assert.Equal(PreAllocationStatus.Removed, (await LoadAsync(onGrandChild.Id)).Status);
    }

    [Fact]
    public async Task CreateDraft_ShouldFailWithoutConfirmationAndLeaveDatabaseUnchanged()
    {
        var seed = await _harness.SeedAsync();
        var other = await _harness.AddSpaceAsync(seed, 30);
        var pre = await _pre.AddAsync(other.Id, seed.TenantId, Hold);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateDraftAsync(seed, [seed.SpaceId], shown: [pre.Id], confirm: false));

        Assert.Equal(LeaseErrorCodes.PreAllocationRemovalNotConfirmed, ex.Code);
        Assert.Equal(PreAllocationStatus.Active, (await LoadAsync(pre.Id)).Status);
        Assert.False(await _context.Leases.AsNoTracking().AnyAsync(lease => lease.TenantId == seed.TenantId));
    }

    [Fact]
    public async Task CreateDraft_ShouldFailWhenShownListDiffers()
    {
        var seed = await _harness.SeedAsync();
        var other = await _harness.AddSpaceAsync(seed, 30);
        var pre = await _pre.AddAsync(other.Id, seed.TenantId, Hold);

        var notShown = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateDraftAsync(seed, [seed.SpaceId], shown: [], confirm: true));
        var staleShown = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateDraftAsync(seed, [seed.SpaceId], shown: [pre.Id, pre.Id + 1000], confirm: true));

        Assert.Equal(LeaseErrorCodes.PreAllocationListChanged, notShown.Code);
        Assert.Equal(LeaseErrorCodes.PreAllocationListChanged, staleShown.Code);
        Assert.Equal(PreAllocationStatus.Active, (await LoadAsync(pre.Id)).Status);
        Assert.False(await _context.Leases.AsNoTracking().AnyAsync(lease => lease.TenantId == seed.TenantId));
    }

    [Fact]
    public async Task CreateDraft_ShouldFailWhenPreAllocationToRemoveIsOutOfScope()
    {
        var seed = await _harness.SeedAsync();
        var inScopeOther = await _harness.AddSpaceAsync(seed, 30);
        var outOfScope = await _harness.AddSpaceAsync(seed, 20);
        var space = await _context.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        await AddEndedLeaseAsync(inScopeOther, seed.TenantId);
        var pre = await _pre.AddAsync(outOfScope.Id, seed.TenantId, Hold);
        var scoped = new LeaseServiceTestHarness(_context, TestScopes.For(space.Path, inScopeOther.Path));

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            scoped.CreateService(seed.ApplicantId).CreateDraftAsync(DraftInput(
                seed, [seed.SpaceId], [pre.Id], confirm: true)));

        Assert.Equal(LeaseErrorCodes.PreAllocationOutOfScope, ex.Code);
        Assert.DoesNotContain(outOfScope.Name, ex.Message);
        Assert.Equal(PreAllocationStatus.Active, (await LoadAsync(pre.Id)).Status);
    }

    [Fact]
    public async Task CreateDraft_ShouldReportOutOfScopeRemovalBeforeListMismatch()
    {
        var seed = await _harness.SeedAsync();
        var inScopeOther = await _harness.AddSpaceAsync(seed, 30);
        var outOfScope = await _harness.AddSpaceAsync(seed, 20);
        var space = await _context.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        await AddEndedLeaseAsync(inScopeOther, seed.TenantId);
        await _pre.AddAsync(outOfScope.Id, seed.TenantId, Hold);
        var scoped = new LeaseServiceTestHarness(_context, TestScopes.For(space.Path, inScopeOther.Path));

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            scoped.CreateService(seed.ApplicantId).CreateDraftAsync(DraftInput(seed, [seed.SpaceId])));

        Assert.Equal(LeaseErrorCodes.PreAllocationOutOfScope, ex.Code);
    }

    [Fact]
    public async Task CreateDraft_ShouldBeBlockedByOtherTenantsActivePreAllocation()
    {
        var seed = await _harness.SeedAsync();
        var root = await _context.Spaces.SingleAsync(space => space.Id == seed.SpaceId);
        var child = await SpaceTestSeed.AddChildAsync(_context, root, $"Alt {seed.Suffix}");
        var otherTenant = await _pre.NewTenantAsync();
        await _pre.AddAsync(child.Id, otherTenant.Id, Hold, start: new DateTime(2030, 3, 1), end: new DateTime(2030, 3, 31));

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => CreateDraftAsync(seed, [root.Id]));

        Assert.Equal(LeaseErrorCodes.SpaceOccupied, ex.Code);
    }

    [Fact]
    public async Task CreateDraft_ShouldIgnoreOtherTenantsExpiredPreAllocation()
    {
        var seed = await _harness.SeedAsync();
        var otherTenant = await _pre.NewTenantAsync();
        await _pre.AddAsync(seed.SpaceId, otherTenant.Id, DateTime.UtcNow.AddDays(-1));

        var lease = await CreateDraftAsync(seed, [seed.SpaceId]);

        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Fact]
    public async Task CreateGroup_ShouldConvertMemberPreAllocationOnGroupSpaceAndRemoveOthers()
    {
        var seed = await _harness.SeedAsync(area: 60, isShared: true);
        var tenantB = await _harness.AddTenantAsync($"b{seed.Suffix}");
        var other = await _harness.AddSpaceAsync(seed, 30);
        var preA = await _pre.AddAsync(other.Id, seed.TenantId, Hold);
        var preB = await _pre.AddAsync(
            seed.SpaceId, tenantB, Hold, start: new DateTime(2030, 2, 1), end: new DateTime(2030, 2, 28));

        var group = await _harness.CreateGroupService(seed.ApplicantId).CreateGroupAsync(
            new CreateLeaseGroupInput(
                seed.SpaceId,
                Start,
                End,
                DueDateRuleType.FixedDayOfMonth,
                10,
                "Grup",
                false,
                [
                    new LeaseGroupMemberInput(null, seed.TenantId, 30, _harness.Rates(seed)),
                    new LeaseGroupMemberInput(null, tenantB, 30, _harness.Rates(seed))
                ],
                seed.ApplicantId,
                [preA.Id],
                true));

        var leases = await _context.Leases.AsNoTracking()
            .Where(lease => lease.LeaseGroupId == group.Id)
            .ToListAsync();
        var storedA = await LoadAsync(preA.Id);
        var storedB = await LoadAsync(preB.Id);
        Assert.Equal(PreAllocationStatus.Removed, storedA.Status);
        Assert.Equal(
            $"Başka alan için taslak: {leases.Single(lease => lease.TenantId == seed.TenantId).LeaseNo}",
            storedA.StatusReason);
        Assert.Equal(PreAllocationStatus.Converted, storedB.Status);
        Assert.Equal(leases.Single(lease => lease.TenantId == tenantB).Id, storedB.LeaseId);
    }

    [Fact]
    public async Task CreateGroup_ShouldRequireConfirmationForMemberPreAllocationRemoval()
    {
        var seed = await _harness.SeedAsync(area: 60, isShared: true);
        var tenantB = await _harness.AddTenantAsync($"b{seed.Suffix}");
        var other = await _harness.AddSpaceAsync(seed, 30);
        var preB = await _pre.AddAsync(other.Id, tenantB, Hold);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ApplicantId).CreateGroupAsync(new CreateLeaseGroupInput(
                seed.SpaceId,
                Start,
                End,
                DueDateRuleType.FixedDayOfMonth,
                10,
                "Grup",
                false,
                [
                    new LeaseGroupMemberInput(null, seed.TenantId, 30, _harness.Rates(seed)),
                    new LeaseGroupMemberInput(null, tenantB, 30, _harness.Rates(seed))
                ],
                seed.ApplicantId,
                [preB.Id],
                false)));

        Assert.Equal(LeaseErrorCodes.PreAllocationRemovalNotConfirmed, ex.Code);
        Assert.Equal(PreAllocationStatus.Active, (await LoadAsync(preB.Id)).Status);
    }

    private static CreateLeaseDraftInput DraftInput(
        LeaseServiceTestHarness.Seed seed,
        int[] spaceIds,
        int[]? shown = null,
        bool confirm = false)
        => new(
            spaceIds,
            seed.TenantId,
            Start,
            End,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Ön tahsis testi",
            [new LeaseRateOverrideInput(seed.RentChargeTypeId, 1000, CalculationMethod.Fixed, 20)],
            seed.ApplicantId,
            false,
            shown,
            confirm);

    private async Task<Lease> CreateDraftAsync(
        LeaseServiceTestHarness.Seed seed,
        int[] spaceIds,
        int[]? shown = null,
        bool confirm = false)
    {
        var lease = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(
            DraftInput(seed, spaceIds, shown, confirm));
        lease.CreatedBy = seed.ApplicantId;
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();
        return lease;
    }

    private Task<PreAllocation> LoadAsync(int id)
        => _context.PreAllocations.AsNoTracking().SingleAsync(item => item.Id == id);

    private async Task AddEndedLeaseAsync(Space space, int tenantId)
    {
        _context.Leases.Add(new Lease
        {
            LeaseNo = $"T-{Guid.NewGuid():N}"[..20],
            TenantId = tenantId,
            Status = LeaseStatus.Ended,
            StartDate = new DateTime(2020, 1, 1),
            EndDate = new DateTime(2020, 12, 31),
            Areas = [new LeaseArea { SpaceId = space.Id, RentedArea = 5m, SnapshotPath = space.Path }]
        });
        await _context.SaveChangesAsync();
    }
}
