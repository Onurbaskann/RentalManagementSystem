using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class LeaseMultiSpaceDraftTests : IDisposable
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 12, 31);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly LeaseServiceTestHarness _harness;

    public LeaseMultiSpaceDraftTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
        _harness = new LeaseServiceTestHarness(_context);
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task CreateDraft_ShouldStoreOneLeaseAreaPerSpaceWithSpaceAreaAsRentedArea()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);

        var lease = await CreateDraftAsync(seed, [seed.SpaceId, second.Id]);

        var areas = await _context.LeaseAreas.AsNoTracking()
            .Where(area => area.LeaseId == lease.Id)
            .OrderBy(area => area.SpaceId)
            .ToListAsync();
        Assert.Equal(2, areas.Count);
        Assert.Equal(50m, areas.Single(area => area.SpaceId == seed.SpaceId).RentedArea);
        Assert.Equal(30m, areas.Single(area => area.SpaceId == second.Id).RentedArea);
        Assert.All(areas, area => Assert.False(string.IsNullOrEmpty(area.SnapshotName)));
    }

    [Fact]
    public async Task UpdateDraft_ShouldReplaceAreasWithNewSpaceList()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        var third = await _harness.AddSpaceAsync(seed, 20);
        var lease = await CreateDraftAsync(seed, [seed.SpaceId, second.Id]);

        await _harness.CreateService(seed.ApplicantId).UpdateDraftAsync(new UpdateLeaseDraftInput(
            lease.Id,
            [second.Id, third.Id],
            seed.TenantId,
            Start,
            End,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Güncel",
            _harness.Rates(seed),
            lease.RowVersion,
            seed.ApplicantId));

        var areas = await _context.LeaseAreas.AsNoTracking()
            .Where(area => area.LeaseId == lease.Id)
            .ToListAsync();
        Assert.Equal(
            new[] { second.Id, third.Id }.Order(),
            areas.Select(area => area.SpaceId).Order());
        Assert.Equal(20m, areas.Single(area => area.SpaceId == third.Id).RentedArea);
    }

    [Fact]
    public async Task UpdateDraft_ShouldRejectRemovingAreaWithFrozenRate_AndKeepData()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        var lease = await CreateDraftAsync(seed, [seed.SpaceId, second.Id]);
        foreach (var rate in await _context.SozlesmeTarifeler.Where(r => r.LeaseId == lease.Id).ToListAsync())
            rate.FrozenAt = Start;
        await _context.SaveChangesAsync();
        var rateCount = await _context.SozlesmeTarifeler.CountAsync(r => r.LeaseId == lease.Id);

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            _harness.CreateService(seed.ApplicantId).UpdateDraftAsync(new UpdateLeaseDraftInput(
                lease.Id,
                [seed.SpaceId],
                seed.TenantId,
                Start,
                End,
                DueDateRuleType.FixedDayOfMonth,
                10,
                "Güncel",
                _harness.Rates(seed),
                lease.RowVersion,
                seed.ApplicantId)));
        _context.ChangeTracker.Clear();

        Assert.Equal("Lease.FrozenRateAreaRemoval", exception.Code);
        Assert.Equal(2, await _context.LeaseAreas.CountAsync(area => area.LeaseId == lease.Id));
        Assert.Equal(rateCount, await _context.SozlesmeTarifeler.CountAsync(r => r.LeaseId == lease.Id));
        Assert.All(
            await _context.SozlesmeTarifeler.AsNoTracking().Where(r => r.LeaseId == lease.Id).ToListAsync(),
            rate => Assert.NotNull(rate.FrozenAt));
    }

    [Fact]
    public async Task ResubmitRevision_ShouldAcceptMultipleSpacesAndReturnToDraft()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        var lease = await CreateDraftAsync(seed, [seed.SpaceId]);
        await _harness.CreateService(seed.ReviewerId).RequestRevisionAsync(new RequestLeaseRevisionInput(
            lease.Id, "Alan ekleyin", lease.RowVersion, seed.ReviewerId));
        await _context.Entry(lease).ReloadAsync();

        await _harness.CreateService(seed.ApplicantId).ResubmitRevisionAsync(new ResubmitLeaseRevisionInput(
            lease.Id,
            [seed.SpaceId, second.Id],
            seed.TenantId,
            Start,
            End,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Güncel",
            _harness.Rates(seed),
            "Tamamlandı",
            lease.RowVersion,
            seed.ApplicantId));

        await _context.Entry(lease).ReloadAsync();
        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.Equal(2, await _context.LeaseAreas.CountAsync(area => area.LeaseId == lease.Id));
    }

    [Fact]
    public async Task CreateDraft_ShouldRejectAncestorAndDescendantInSameLease()
    {
        var seed = await _harness.SeedAsync();
        var root = await _context.Spaces.SingleAsync(space => space.Id == seed.SpaceId);
        var child = await SpaceTestSeed.AddChildAsync(_context, root, $"Alt {seed.Suffix}");

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateDraftAsync(seed, [seed.SpaceId, child.Id]));

        Assert.Equal(LeaseErrorCodes.NestedSpaces, ex.Code);
    }

    [Fact]
    public async Task CreateDraft_ShouldRejectDuplicateAndEmptySpaceList()
    {
        var seed = await _harness.SeedAsync();

        var duplicate = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateDraftAsync(seed, [seed.SpaceId, seed.SpaceId]));
        var empty = await Assert.ThrowsAnyAsync<BusinessException>(() => CreateDraftAsync(seed, []));

        Assert.Equal(LeaseErrorCodes.DuplicateSpace, duplicate.Code);
        Assert.Equal(LeaseErrorCodes.SpaceRequired, empty.Code);
    }

    [Fact]
    public async Task CreateDraft_ShouldRejectSharedSpaceOutsideGroupFlow()
    {
        var seed = await _harness.SeedAsync(isShared: true);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateDraftAsync(seed, [seed.SpaceId]));

        Assert.Equal("Lease.SharedSpaceGroupOnly", ex.Code);
    }

    [Fact]
    public async Task Occupancy_ShouldBeBlockedByLeaseOnAncestorAndOnDescendant_ButNotBySibling()
    {
        var seed = await _harness.SeedAsync();
        var root = await _context.Spaces.SingleAsync(space => space.Id == seed.SpaceId);
        var childA = await SpaceTestSeed.AddChildAsync(_context, root, $"A {seed.Suffix}");
        var childB = await SpaceTestSeed.AddChildAsync(_context, root, $"B {seed.Suffix}");
        var otherTenant = await _harness.AddTenantAsync(seed.Suffix);
        await AddLeaseAsync(childA, otherTenant, LeaseStatus.Active, Start, End);

        var ancestor = await Assert.ThrowsAnyAsync<BusinessException>(() => CreateDraftAsync(seed, [root.Id]));
        var sibling = await CreateDraftAsync(seed, [childB.Id]);
        var self = await Assert.ThrowsAnyAsync<BusinessException>(() => CreateDraftAsync(seed, [childA.Id]));

        Assert.Equal(LeaseErrorCodes.SpaceOccupied, ancestor.Code);
        Assert.Equal(LeaseErrorCodes.SpaceOccupied, self.Code);
        Assert.Equal(LeaseStatus.Draft, sibling.Status);
    }

    [Fact]
    public async Task Occupancy_ShouldBeBlockedByLeaseOnAncestorOfRequestedChild()
    {
        var seed = await _harness.SeedAsync();
        var root = await _context.Spaces.SingleAsync(space => space.Id == seed.SpaceId);
        var child = await SpaceTestSeed.AddChildAsync(_context, root, $"Alt {seed.Suffix}");
        var otherTenant = await _harness.AddTenantAsync(seed.Suffix);
        await AddLeaseAsync(root, otherTenant, LeaseStatus.Active, Start, End);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => CreateDraftAsync(seed, [child.Id]));

        Assert.Equal(LeaseErrorCodes.SpaceOccupied, ex.Code);
    }

    [Fact]
    public async Task Occupancy_ShouldBeBlockedByEndedLeaseRange_ButNotAfterIt()
    {
        var seed = await _harness.SeedAsync();
        var root = await _context.Spaces.SingleAsync(space => space.Id == seed.SpaceId);
        var otherTenant = await _harness.AddTenantAsync(seed.Suffix);
        await AddLeaseAsync(root, otherTenant, LeaseStatus.Ended, Start, new DateTime(2030, 6, 30));

        var inside = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateDraftAsync(seed, [root.Id], new DateTime(2030, 6, 30), End));
        var after = await CreateDraftAsync(seed, [root.Id], new DateTime(2030, 7, 1), End);

        Assert.Equal(LeaseErrorCodes.SpaceOccupied, inside.Code);
        Assert.Equal(LeaseStatus.Draft, after.Status);
    }

    [Fact]
    public async Task Occupancy_ShouldFreeTerminatedLeaseAfterTerminationDate()
    {
        var seed = await _harness.SeedAsync();
        var root = await _context.Spaces.SingleAsync(space => space.Id == seed.SpaceId);
        var otherTenant = await _harness.AddTenantAsync(seed.Suffix);
        await AddLeaseAsync(root, otherTenant, LeaseStatus.Terminated, Start, End, new DateTime(2030, 6, 30));

        var onTerminationDay = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateDraftAsync(seed, [root.Id], new DateTime(2030, 6, 30), End));
        var afterTermination = await CreateDraftAsync(seed, [root.Id], new DateTime(2030, 7, 1), End);

        Assert.Equal(LeaseErrorCodes.SpaceOccupied, onTerminationDay.Code);
        Assert.Equal(LeaseStatus.Draft, afterTermination.Status);
    }

    [Fact]
    public async Task Occupancy_ShouldBeBlockedBySameTenantsOwnLease()
    {
        var seed = await _harness.SeedAsync();
        var root = await _context.Spaces.SingleAsync(space => space.Id == seed.SpaceId);
        await AddLeaseAsync(root, seed.TenantId, LeaseStatus.Active, Start, End);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => CreateDraftAsync(seed, [root.Id]));

        Assert.Equal(LeaseErrorCodes.SpaceOccupied, ex.Code);
    }

    [Fact]
    public async Task UpdateDraft_ShouldIgnoreOwnLeaseWhenCheckingOccupancy()
    {
        var seed = await _harness.SeedAsync();
        var lease = await CreateDraftAsync(seed, [seed.SpaceId]);

        await _harness.CreateService(seed.ApplicantId).UpdateDraftAsync(new UpdateLeaseDraftInput(
            lease.Id,
            [seed.SpaceId],
            seed.TenantId,
            Start,
            End.AddDays(-1),
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Güncel",
            _harness.Rates(seed),
            lease.RowVersion,
            seed.ApplicantId));

        await _context.Entry(lease).ReloadAsync();
        Assert.Equal(End.AddDays(-1), lease.EndDate);
    }

    [Fact]
    public async Task Approve_ShouldActivateMultiSpaceLeaseAndFreezeRatePerArea()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        var lease = await CreateDraftAsync(seed, [seed.SpaceId, second.Id]);
        await _harness.AddAllRequiredDocumentsAsync(lease.Id);

        await _harness.CreateService(seed.ReviewerId).ApproveAsync(
            new ApproveLeaseInput(
                lease.Id, null, lease.RowVersion, seed.ReviewerId,
                await ApprovalDecisions.ForLeaseAsync(_context, lease.Id)));

        await _context.Entry(lease).ReloadAsync();
        Assert.Equal(LeaseStatus.Active, lease.Status);
        var rows = await _context.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == lease.Id && rate.ChargeTypeId == seed.RentChargeTypeId)
            .ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.NotNull(row.FrozenAt));
    }

    [Fact]
    public async Task Approve_ShouldStillWorkForSingleSpaceLease()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await CreateDraftAsync(seed, [seed.SpaceId]);
        await _harness.AddAllRequiredDocumentsAsync(lease.Id);

        await _harness.CreateService(seed.ReviewerId).ApproveAsync(
            new ApproveLeaseInput(
                lease.Id, null, lease.RowVersion, seed.ReviewerId,
                await ApprovalDecisions.ForLeaseAsync(_context, lease.Id)));

        await _context.Entry(lease).ReloadAsync();
        Assert.Equal(LeaseStatus.Active, lease.Status);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(364, true)]
    [InlineData(365, false)]
    public async Task Terminate_ShouldAcceptOnlyDatesWithinLeasePeriodInclusive(int dayOffset, bool accepted)
    {
        var seed = await _harness.SeedAsync();
        var lease = await CreateDraftAsync(seed, [seed.SpaceId]);
        lease.Status = LeaseStatus.Active;
        await _context.SaveChangesAsync();
        var terminationDate = Start.AddDays(dayOffset);

        var terminate = () => _harness.CreateService(seed.ReviewerId).TerminateAsync(
            new TerminateLeaseInput(lease.Id, terminationDate, "Test fesih", null));

        if (accepted)
        {
            await terminate();
            await _context.Entry(lease).ReloadAsync();
            Assert.Equal(LeaseStatus.Terminated, lease.Status);
            Assert.Equal(terminationDate, lease.TerminationDate);
        }
        else
        {
            var ex = await Assert.ThrowsAnyAsync<BusinessException>(terminate);
            Assert.Equal(LeaseErrorCodes.TerminationDateOutOfRange, ex.Code);
            await _context.Entry(lease).ReloadAsync();
            Assert.Equal(LeaseStatus.Active, lease.Status);
        }
    }

    private async Task<Lease> CreateDraftAsync(
        LeaseServiceTestHarness.Seed seed,
        int[] spaceIds,
        DateTime? start = null,
        DateTime? end = null)
    {
        var lease = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            spaceIds,
            seed.TenantId,
            start ?? Start,
            end ?? End,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Çok alanlı test",
            _harness.Rates(seed),
            seed.ApplicantId));
        lease.CreatedBy = seed.ApplicantId;
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();
        return lease;
    }

    private async Task AddLeaseAsync(
        Space space,
        int tenantId,
        LeaseStatus status,
        DateTime start,
        DateTime end,
        DateTime? terminationDate = null)
    {
        _context.Leases.Add(new Lease
        {
            LeaseNo = $"T-{Guid.NewGuid():N}"[..20],
            TenantId = tenantId,
            Status = status,
            StartDate = start,
            EndDate = end,
            TerminationDate = terminationDate,
            Areas = [new LeaseArea { SpaceId = space.Id, RentedArea = 5m, SnapshotPath = space.Path }]
        });
        await _context.SaveChangesAsync();
    }
}
