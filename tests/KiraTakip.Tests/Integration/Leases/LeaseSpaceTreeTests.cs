using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Tests.Integration.PreAllocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class LeaseSpaceTreeTests : IDisposable
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 12, 31);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly LeaseServiceTestHarness _harness;
    private readonly PreAllocationTestContext _pre;

    public LeaseSpaceTreeTests(DatabaseFixture fixture)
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

    private async Task<(LeaseServiceTestHarness.Seed Seed, Space Root, Space Office1, Space Office2)> SeedTreeAsync()
    {
        var seed = await _harness.SeedAsync(area: 100);
        var root = await _context.Spaces.SingleAsync(space => space.Id == seed.SpaceId);
        var office1 = await SpaceTestSeed.AddChildAsync(_context, root, $"Ofis 1 {seed.Suffix}", 40);
        var office2 = await SpaceTestSeed.AddChildAsync(_context, root, $"Ofis 2 {seed.Suffix}", 60);
        return (seed, root, office1, office2);
    }

    private Task<IReadOnlyList<LeaseSpaceTreeNodeDto>> TreeAsync(
        LeaseServiceTestHarness harness,
        string actorUserId,
        int rootId,
        int? tenantId = null,
        int? leaseId = null,
        DateTime? start = null,
        DateTime? end = null,
        bool shared = false)
        => harness.CreateService(actorUserId).GetSpaceTreeAsync(
            new GetLeaseSpaceTreeInput(rootId, start ?? Start, end ?? End, tenantId, leaseId, shared));

    [Fact]
    public async Task SpaceTree_ShouldReturnPreorderedNodesWithDepth()
    {
        var (seed, root, office1, office2) = await SeedTreeAsync();

        var nodes = await TreeAsync(_harness, seed.ApplicantId, root.Id);

        Assert.Equal([root.Id, office1.Id, office2.Id], nodes.Select(node => node.Id));
        Assert.Equal([0, 1, 1], nodes.Select(node => node.Depth));
        Assert.Null(nodes[0].ParentId);
        Assert.Equal(root.Id, nodes[1].ParentId);
        Assert.All(nodes, node => Assert.Equal(LeaseSpaceNodeState.Selectable, node.State));
        Assert.EndsWith($"Ofis 1 {seed.Suffix}", nodes[1].NamePath);
    }

    [Fact]
    public async Task SpaceTree_ShouldMarkLeaseHeldNodesAndAncestorsOccupied_ForSelectedDatesOnly()
    {
        var (seed, root, office1, office2) = await SeedTreeAsync();
        var lease = await _harness.CreateDraftAsync(seed, Start, End, office1.Id);

        var overlapping = await TreeAsync(_harness, seed.ApplicantId, root.Id);
        var later = await TreeAsync(
            _harness, seed.ApplicantId, root.Id, start: new DateTime(2031, 1, 1), end: new DateTime(2031, 12, 31));
        var excludingOwn = await TreeAsync(_harness, seed.ApplicantId, root.Id, leaseId: lease.Id);

        Assert.Equal(LeaseSpaceNodeState.Occupied, overlapping.Single(node => node.Id == root.Id).State);
        Assert.Equal(LeaseSpaceNodeState.Occupied, overlapping.Single(node => node.Id == office1.Id).State);
        Assert.Equal(LeaseSpaceNodeState.Selectable, overlapping.Single(node => node.Id == office2.Id).State);
        Assert.All(later, node => Assert.Equal(LeaseSpaceNodeState.Selectable, node.State));
        Assert.All(excludingOwn, node => Assert.Equal(LeaseSpaceNodeState.Selectable, node.State));
        Assert.False(overlapping.Single(node => node.Id == office1.Id).IsSelectable);
    }

    [Fact]
    public async Task SpaceTree_ShouldDistinguishOwnAndOtherTenantsPreAllocation()
    {
        var (seed, root, office1, office2) = await SeedTreeAsync();
        var otherTenant = await _pre.NewTenantAsync();
        await _pre.AddAsync(office1.Id, seed.TenantId, Hold, start: new DateTime(2030, 3, 1), end: new DateTime(2030, 3, 31));
        await _pre.AddAsync(office2.Id, otherTenant.Id, Hold, start: new DateTime(2030, 3, 1), end: new DateTime(2030, 3, 31));

        var asOwner = await TreeAsync(_harness, seed.ApplicantId, root.Id, tenantId: seed.TenantId);
        var withoutTenant = await TreeAsync(_harness, seed.ApplicantId, root.Id);

        Assert.Equal(LeaseSpaceNodeState.OwnPreAllocation, asOwner.Single(node => node.Id == office1.Id).State);
        Assert.True(asOwner.Single(node => node.Id == office1.Id).IsSelectable);
        Assert.Equal(LeaseSpaceNodeState.PreAllocated, asOwner.Single(node => node.Id == office2.Id).State);
        Assert.Equal(LeaseSpaceNodeState.PreAllocated, asOwner.Single(node => node.Id == root.Id).State);
        Assert.Equal(LeaseSpaceNodeState.PreAllocated, withoutTenant.Single(node => node.Id == office1.Id).State);
    }

    [Fact]
    public async Task SpaceTree_ShouldIgnoreExpiredAndNonOverlappingPreAllocations()
    {
        var (seed, root, office1, office2) = await SeedTreeAsync();
        var otherTenant = await _pre.NewTenantAsync();
        await _pre.AddAsync(office1.Id, otherTenant.Id, DateTime.UtcNow.AddDays(-1));
        await _pre.AddAsync(office2.Id, otherTenant.Id, Hold, start: new DateTime(2031, 3, 1), end: new DateTime(2031, 3, 31));

        var nodes = await TreeAsync(_harness, seed.ApplicantId, root.Id, tenantId: seed.TenantId);

        Assert.All(nodes, node => Assert.Equal(LeaseSpaceNodeState.Selectable, node.State));
    }

    [Fact]
    public async Task SpaceTree_ShouldMarkNonRentableAndMismatchedSharingNodesNotSelectable()
    {
        var (seed, root, office1, office2) = await SeedTreeAsync();
        office1.Usage = KiraTakip.Models.Enums.SpaceUsage.NotRentable;
        office2.IsShared = true;
        await _context.SaveChangesAsync();

        var normal = await TreeAsync(_harness, seed.ApplicantId, root.Id);
        var shared = await TreeAsync(_harness, seed.ApplicantId, root.Id, shared: true);

        Assert.Equal(LeaseSpaceNodeState.NotSelectable, normal.Single(node => node.Id == office1.Id).State);
        Assert.Equal(LeaseSpaceNodeState.NotSelectable, normal.Single(node => node.Id == office2.Id).State);
        Assert.Equal(LeaseSpaceNodeState.Selectable, normal.Single(node => node.Id == root.Id).State);
        Assert.Equal(LeaseSpaceNodeState.Selectable, shared.Single(node => node.Id == office2.Id).State);
        Assert.Equal(LeaseSpaceNodeState.NotSelectable, shared.Single(node => node.Id == root.Id).State);
    }

    [Fact]
    public async Task SpaceTree_ShouldOmitInactiveSubtrees()
    {
        var (seed, root, office1, office2) = await SeedTreeAsync();
        var desk = await SpaceTestSeed.AddChildAsync(_context, office1, $"Masa {seed.Suffix}", 5);
        office1.IsActive = false;
        await _context.SaveChangesAsync();

        var nodes = await TreeAsync(_harness, seed.ApplicantId, root.Id);

        Assert.Equal([root.Id, office2.Id], nodes.Select(node => node.Id));
        Assert.DoesNotContain(nodes, node => node.Id == desk.Id);
    }

    [Fact]
    public async Task SpaceTree_ShouldBeEmptyForRootOutsideScope()
    {
        var (seed, root, office1, _) = await SeedTreeAsync();
        var otherRoot = await _harness.AddSpaceAsync(seed, 10);
        var scoped = new LeaseServiceTestHarness(_context, TestScopes.For(otherRoot.Path));

        var outsideRoot = await TreeAsync(scoped, seed.ApplicantId, root.Id);
        var outsideChild = await TreeAsync(scoped, seed.ApplicantId, office1.Id);
        var inside = await TreeAsync(scoped, seed.ApplicantId, otherRoot.Id);

        Assert.Empty(outsideRoot);
        Assert.Empty(outsideChild);
        Assert.Equal([otherRoot.Id], inside.Select(node => node.Id));
    }

    [Fact]
    public async Task SpaceTree_ShouldBeEmptyForAncestorOfScopeRootAndListOnlyScopedSubtree()
    {
        var (seed, root, office1, office2) = await SeedTreeAsync();
        var scoped = new LeaseServiceTestHarness(_context, TestScopes.For(office1.Path));

        var ancestor = await TreeAsync(scoped, seed.ApplicantId, root.Id);
        var scopeRoot = await TreeAsync(scoped, seed.ApplicantId, office1.Id);
        var sibling = await TreeAsync(scoped, seed.ApplicantId, office2.Id);

        Assert.Empty(ancestor);
        Assert.Equal([office1.Id], scopeRoot.Select(node => node.Id));
        Assert.Empty(sibling);
        Assert.Contains(seed.Suffix, scopeRoot[0].NamePath);
    }

    [Fact]
    public async Task SpaceTree_ShouldRejectInvalidDateRange()
    {
        var (seed, root, _, _) = await SeedTreeAsync();

        await Assert.ThrowsAnyAsync<BusinessException>(() =>
            TreeAsync(_harness, seed.ApplicantId, root.Id, start: End, end: Start));
    }

    [Fact]
    public async Task SpaceTreeRoots_ShouldListGlobalRootsAndScopeEntryPointsOnly()
    {
        var (seed, root, office1, office2) = await SeedTreeAsync();
        var scoped = new LeaseServiceTestHarness(_context, TestScopes.For(office1.Path, office2.Path, root.Path));

        var global = await _harness.CreateService(seed.ApplicantId).GetSpaceTreeRootsAsync();
        var scopedRoots = await scoped.CreateService(seed.ApplicantId).GetSpaceTreeRootsAsync();
        var onlyOffices = await new LeaseServiceTestHarness(_context, TestScopes.For(office1.Path, office2.Path))
            .CreateService(seed.ApplicantId).GetSpaceTreeRootsAsync();

        Assert.Contains(global, item => item.Id == root.Id);
        Assert.DoesNotContain(global, item => item.Id == office1.Id);
        Assert.Equal([root.Id], scopedRoots.Select(item => item.Id));
        Assert.Equal(
            new[] { office1.Id, office2.Id }.Order(),
            onlyOffices.Select(item => item.Id).Order());
    }

    [Fact]
    public async Task SpaceOptions_ShouldReturnOnlyScopedSpacesWithNamePath()
    {
        var (seed, root, office1, office2) = await SeedTreeAsync();
        var scoped = new LeaseServiceTestHarness(_context, TestScopes.For(office1.Path));

        var options = await scoped.CreateService(seed.ApplicantId)
            .GetSpaceOptionsAsync([root.Id, office1.Id, office2.Id]);

        var option = Assert.Single(options);
        Assert.Equal(office1.Id, option.Id);
        Assert.Equal(40m, option.Area);
        Assert.Contains(" / ", option.NamePath);
    }

    [Fact]
    public async Task PreAllocationPreview_ShouldListConvertAndRemoveWithNamesAndDates()
    {
        var (seed, root, office1, office2) = await SeedTreeAsync();
        var onDraftSpace = await _pre.AddAsync(
            office1.Id, seed.TenantId, Hold, start: new DateTime(2030, 3, 1), end: new DateTime(2030, 3, 31));
        var onOtherSpace = await _pre.AddAsync(
            office2.Id, seed.TenantId, Hold, start: new DateTime(2030, 4, 1), end: new DateTime(2030, 4, 30));

        var preview = await _harness.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
            new GetLeasePreAllocationPreviewInput([office1.Id], [seed.TenantId], Start, End));

        Assert.Equal([onDraftSpace.Id], preview.ToConvert.Select(item => item.Id));
        var removed = Assert.Single(preview.ToRemove);
        Assert.Equal(onOtherSpace.Id, removed.Id);
        Assert.Contains($"Ofis 2 {seed.Suffix}", removed.SpaceNamePath);
        Assert.Equal(new DateTime(2030, 4, 1), removed.StartDate);
        Assert.False(preview.HasOutOfScopeRemoval);
    }

    [Fact]
    public async Task PreAllocationPreview_ShouldNotExposeOutOfScopeRemovalButFlagIt()
    {
        var (seed, _, office1, office2) = await SeedTreeAsync();
        await _harness.CreateDraftAsync(seed, Start, End, office1.Id);
        var outOfScope = await _pre.AddAsync(office2.Id, seed.TenantId, Hold);
        var scoped = new LeaseServiceTestHarness(_context, TestScopes.For(office1.Path));

        var preview = await scoped.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
            new GetLeasePreAllocationPreviewInput([office1.Id], [seed.TenantId], Start, End));

        Assert.Empty(preview.ToRemove);
        Assert.Empty(preview.ToConvert);
        Assert.True(preview.HasOutOfScopeRemoval);
        Assert.DoesNotContain(preview.ToRemove, item => item.Id == outOfScope.Id);
    }

    [Fact]
    public async Task PreAllocationPreview_ShouldIgnoreSpaceOutsideScope()
    {
        var (seed, _, office1, office2) = await SeedTreeAsync();
        await _harness.CreateDraftAsync(seed, Start, End, office1.Id);
        await _pre.AddAsync(office2.Id, seed.TenantId, Hold);
        var scoped = new LeaseServiceTestHarness(_context, TestScopes.For(office1.Path));

        var preview = await scoped.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
            new GetLeasePreAllocationPreviewInput([office1.Id, office2.Id], [seed.TenantId], Start, End));

        Assert.Empty(preview.ToConvert);
        Assert.Empty(preview.ToRemove);
        Assert.True(preview.HasOutOfScopeRemoval);
    }

    [Fact]
    public async Task PreAllocationPreview_ShouldIgnoreTenantOutsideScope()
    {
        var (seed, _, office1, office2) = await SeedTreeAsync();
        await _pre.AddAsync(office2.Id, seed.TenantId, Hold);
        var scoped = new LeaseServiceTestHarness(_context, TestScopes.For(office1.Path));

        var preview = await scoped.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
            new GetLeasePreAllocationPreviewInput([office1.Id], [seed.TenantId], Start, End));

        Assert.Empty(preview.ToRemove);
        Assert.Empty(preview.ToConvert);
        Assert.False(preview.HasOutOfScopeRemoval);
    }

    [Fact]
    public async Task SpaceTree_ShouldTreatTenantOutsideScopeAsNoTenant()
    {
        var (seed, _, office1, office2) = await SeedTreeAsync();
        await _pre.AddAsync(office1.Id, seed.TenantId, Hold, start: new DateTime(2030, 3, 1), end: new DateTime(2030, 3, 31));
        var scoped = new LeaseServiceTestHarness(_context, TestScopes.For(office1.Path));

        var nodes = await TreeAsync(scoped, seed.ApplicantId, office1.Id, tenantId: seed.TenantId);

        Assert.Equal(LeaseSpaceNodeState.PreAllocated, Assert.Single(nodes).State);
    }

    [Fact]
    public async Task PreAllocationPreview_ShouldBeEmptyWithoutSpacesOrTenants()
    {
        var (seed, _, office1, _) = await SeedTreeAsync();
        var service = _harness.CreateService(seed.ApplicantId);

        var noTenant = await service.GetPreAllocationPreviewAsync(
            new GetLeasePreAllocationPreviewInput([office1.Id], [], Start, End));
        var noSpace = await service.GetPreAllocationPreviewAsync(
            new GetLeasePreAllocationPreviewInput([], [seed.TenantId], Start, End));

        Assert.Empty(noTenant.ToRemove);
        Assert.Empty(noSpace.ToRemove);
    }
}
