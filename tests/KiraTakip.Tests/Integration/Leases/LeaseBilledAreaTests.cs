using KiraTakip.Authorization;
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
public class LeaseBilledAreaTests : IDisposable
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 12, 31);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly LeaseServiceTestHarness _harness;

    public LeaseBilledAreaTests(DatabaseFixture fixture)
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

    private Task<Lease> CreateAsync(
        LeaseServiceTestHarness.Seed seed,
        IReadOnlyList<int> spaceIds,
        IReadOnlyList<LeaseSpaceAreaInput>? billed,
        bool canEdit)
        => CreateCoreAsync(seed, spaceIds, billed, canEdit);

    private async Task<Lease> CreateCoreAsync(
        LeaseServiceTestHarness.Seed seed,
        IReadOnlyList<int> spaceIds,
        IReadOnlyList<LeaseSpaceAreaInput>? billed,
        bool canEdit)
    {
        var lease = await _harness.LoadLeaseAsync(await Service(seed.ApplicantId, canEdit).CreateDraftAsync(new CreateLeaseDraftInput(
            spaceIds,
            seed.TenantId,
            Start,
            End,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Test",
            _harness.Rates(seed),
            BilledAreas: billed)));
        lease.CreatedBy = seed.ApplicantId;
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();
        return lease;
    }

    private async Task UpdateAsync(
        LeaseServiceTestHarness.Seed seed,
        Lease lease,
        IReadOnlyList<int> spaceIds,
        IReadOnlyList<LeaseSpaceAreaInput>? billed,
        bool canEdit)
    {
        await _context.Entry(lease).ReloadAsync();
        await Service(seed.ApplicantId, canEdit).UpdateDraftAsync(new UpdateLeaseDraftInput(
            lease.Id,
            spaceIds,
            seed.TenantId,
            Start,
            End,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Güncel",
            _harness.Rates(seed),
            lease.RowVersion,
            BilledAreas: billed));
    }

    private LeaseService Service(string actorUserId, bool canEdit)
        => canEdit
            ? _harness.CreateService(actorUserId, PermissionCatalog.Lease.EditBilledArea)
            : _harness.CreateService(actorUserId);

    private async Task<Dictionary<int, decimal>> RentedAreasAsync(int leaseId)
        => await _context.LeaseAreas.AsNoTracking()
            .Where(area => area.LeaseId == leaseId)
            .ToDictionaryAsync(area => area.SpaceId, area => area.RentedArea);

    private async Task<List<string?>> BilledHistoryAsync(int leaseId)
        => await _context.SozlesmeIncelemeGecmisleri.AsNoTracking()
            .Where(history => history.LeaseId == leaseId && history.ActionType == LeaseReviewActionType.BilledAreaChanged)
            .OrderBy(history => history.Id)
            .Select(history => history.Explanation)
            .ToListAsync();

    [Fact]
    public async Task CreateDraft_WithPermission_ShouldStoreBilledAreaAndLogIt()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);

        var lease = await CreateAsync(seed, [seed.SpaceId, second.Id], [new(seed.SpaceId, 40m)], canEdit: true);

        var rented = await RentedAreasAsync(lease.Id);
        Assert.Equal(40m, rented[seed.SpaceId]);
        Assert.Equal(30m, rented[second.Id]);
        var history = Assert.Single(await BilledHistoryAsync(lease.Id));
        Assert.EndsWith(": 50,00 → 40,00 m²", history);
        Assert.Equal(
            2,
            await _context.LeaseAreas.CountAsync(area => area.LeaseId == lease.Id && area.SnapshotArea > 0));
    }

    [Fact]
    public async Task CreateDraft_WithoutPermission_ShouldRejectDifferentValueAndAcceptPhysicalValue()
    {
        var seed = await _harness.SeedAsync(area: 50);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateAsync(seed, [seed.SpaceId], [new(seed.SpaceId, 40m)], canEdit: false));
        Assert.Equal(LeaseErrorCodes.BilledAreaForbidden, ex.Code);

        _context.ChangeTracker.Clear();
        var lease = await CreateAsync(seed, [seed.SpaceId], [new(seed.SpaceId, 50m)], canEdit: false);
        Assert.Equal(50m, (await RentedAreasAsync(lease.Id))[seed.SpaceId]);
        Assert.Empty(await BilledHistoryAsync(lease.Id));
    }

    [Fact]
    public async Task UpdateDraft_ShouldKeepBilledArea_WhenInputIsNullOrSame_AndNotLogAgain()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await CreateAsync(seed, [seed.SpaceId], [new(seed.SpaceId, 40m)], canEdit: true);

        await UpdateAsync(seed, lease, [seed.SpaceId], null, canEdit: false);
        Assert.Equal(40m, (await RentedAreasAsync(lease.Id))[seed.SpaceId]);

        await UpdateAsync(seed, lease, [seed.SpaceId], [new(seed.SpaceId, 40m)], canEdit: false);
        Assert.Equal(40m, (await RentedAreasAsync(lease.Id))[seed.SpaceId]);

        await UpdateAsync(seed, lease, [seed.SpaceId], null, canEdit: true);
        Assert.Equal(40m, (await RentedAreasAsync(lease.Id))[seed.SpaceId]);
        Assert.Single(await BilledHistoryAsync(lease.Id));
    }

    [Fact]
    public async Task UpdateDraft_WithoutPermission_ShouldRejectChangeAndKeepStoredValue()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await CreateAsync(seed, [seed.SpaceId], [new(seed.SpaceId, 40m)], canEdit: true);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            UpdateAsync(seed, lease, [seed.SpaceId], [new(seed.SpaceId, 50m)], canEdit: false));

        Assert.Equal(LeaseErrorCodes.BilledAreaForbidden, ex.Code);
        _context.ChangeTracker.Clear();
        Assert.Equal(40m, (await RentedAreasAsync(lease.Id))[seed.SpaceId]);
    }

    [Fact]
    public async Task UpdateDraft_WithPermission_ShouldChangeAndLogOldAndNewValue()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await CreateAsync(seed, [seed.SpaceId], [new(seed.SpaceId, 40m)], canEdit: true);

        await UpdateAsync(seed, lease, [seed.SpaceId], [new(seed.SpaceId, 50m)], canEdit: true);

        Assert.Equal(50m, (await RentedAreasAsync(lease.Id))[seed.SpaceId]);
        var history = await BilledHistoryAsync(lease.Id);
        Assert.Equal(2, history.Count);
        Assert.EndsWith(": 40,00 → 50,00 m²", history[1]);
    }

    [Fact]
    public async Task ResubmitRevision_ShouldKeepBilledArea()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await CreateAsync(seed, [seed.SpaceId], [new(seed.SpaceId, 40m)], canEdit: true);
        await _harness.CreateService(seed.ReviewerId).RequestRevisionAsync(new RequestLeaseRevisionInput(
            lease.Id, "Gözden geçirin", lease.RowVersion));
        await _context.Entry(lease).ReloadAsync();

        await _harness.CreateService(seed.ApplicantId).ResubmitRevisionAsync(new ResubmitLeaseRevisionInput(
            lease.Id,
            [seed.SpaceId],
            seed.TenantId,
            Start,
            End,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Güncel",
            _harness.Rates(seed),
            "Tamamlandı",
            lease.RowVersion));

        await _context.Entry(lease).ReloadAsync();
        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.Equal(40m, (await RentedAreasAsync(lease.Id))[seed.SpaceId]);
        Assert.Single(await BilledHistoryAsync(lease.Id));
    }

    [Fact]
    public async Task UpdateDraft_NewlyAddedArea_ShouldStartWithPhysicalArea_AndRemovedAreaIsDeleted()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        var third = await _harness.AddSpaceAsync(seed, 20);
        var lease = await CreateAsync(seed, [seed.SpaceId, second.Id], [new(second.Id, 25m)], canEdit: true);

        await UpdateAsync(seed, lease, [second.Id, third.Id], null, canEdit: false);

        var rented = await RentedAreasAsync(lease.Id);
        Assert.Equal(2, rented.Count);
        Assert.Equal(25m, rented[second.Id]);
        Assert.Equal(20m, rented[third.Id]);
        Assert.False(rented.ContainsKey(seed.SpaceId));
    }

    [Fact]
    public async Task UpdateDraft_WithoutPermission_ShouldRejectDifferentValueForNewlyAddedArea()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        var lease = await CreateAsync(seed, [seed.SpaceId], null, canEdit: false);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            UpdateAsync(seed, lease, [seed.SpaceId, second.Id], [new(second.Id, 10m)], canEdit: false));

        Assert.Equal(LeaseErrorCodes.BilledAreaForbidden, ex.Code);
    }

    [Fact]
    public async Task BilledAreas_ForUnselectedSpace_ShouldBeRejected()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var other = await _harness.AddSpaceAsync(seed, 30);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateAsync(seed, [seed.SpaceId], [new(other.Id, 10m)], canEdit: true));

        Assert.Equal(LeaseErrorCodes.BilledAreaSpaceNotSelected, ex.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task BilledArea_NotPositive_ShouldBeRejected(int value)
    {
        var seed = await _harness.SeedAsync(area: 50);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            CreateAsync(seed, [seed.SpaceId], [new(seed.SpaceId, value)], canEdit: true));

        Assert.Equal("Lease.RentedAreaRequired", ex.Code);
    }

    [Fact]
    public async Task CreateDraft_ShouldWriteOneHistoryRecordPerChangedArea()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var second = await _harness.AddSpaceAsync(seed, 30);
        var third = await _harness.AddSpaceAsync(seed, 20);

        var lease = await CreateAsync(
            seed,
            [seed.SpaceId, second.Id, third.Id],
            [new(seed.SpaceId, 45m), new(second.Id, 30m), new(third.Id, 5.5m)],
            canEdit: true);

        var history = await BilledHistoryAsync(lease.Id);
        Assert.Equal(2, history.Count);
        Assert.Contains(history, text => text!.EndsWith(": 50,00 → 45,00 m²"));
        Assert.Contains(history, text => text!.EndsWith(": 20,00 → 5,50 m²"));
        Assert.All(
            await _context.SozlesmeIncelemeGecmisleri.AsNoTracking()
                .Where(item => item.LeaseId == lease.Id && item.ActionType == LeaseReviewActionType.BilledAreaChanged)
                .ToListAsync(),
            item =>
            {
                Assert.Equal(LeaseStatus.Draft, item.FromStatus);
                Assert.Equal(LeaseStatus.Draft, item.ToStatus);
                Assert.Equal(seed.ApplicantId, item.ActorUserId);
            });
    }

    [Fact]
    public async Task Approval_ShouldKeepBilledArea_AndFixSnapshotToPhysicalArea_AndBlockFurtherEdits()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await CreateAsync(seed, [seed.SpaceId], [new(seed.SpaceId, 40m)], canEdit: true);
        await _harness.AddAllRequiredDocumentsAsync(lease.Id);
        await _context.Entry(lease).ReloadAsync();

        await _harness.CreateService(seed.ReviewerId).ApproveAsync(new ApproveLeaseInput(
            lease.Id,
            "Onaylandı",
            lease.RowVersion,
            await ApprovalDecisions.ForLeaseAsync(_context, lease.Id)));

        _context.ChangeTracker.Clear();
        var area = await _context.LeaseAreas.AsNoTracking().SingleAsync(item => item.LeaseId == lease.Id);
        Assert.Equal(40m, area.RentedArea);
        Assert.Equal(50m, area.SnapshotArea);

        var reloaded = await _context.Leases.AsNoTracking().SingleAsync(item => item.Id == lease.Id);
        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => Service(seed.ApplicantId, canEdit: true)
            .UpdateDraftAsync(new UpdateLeaseDraftInput(
                lease.Id,
                [seed.SpaceId],
                seed.TenantId,
                Start,
                End,
                DueDateRuleType.FixedDayOfMonth,
                10,
                "Aktif",
                _harness.Rates(seed),
                reloaded.RowVersion,
                BilledAreas: [new(seed.SpaceId, 10m)])));
        Assert.Contains(ex.Code, new[] { "Lease.DraftNotFound", "Lease.InvalidDraftStatus" });
        _context.ChangeTracker.Clear();
        Assert.Equal(40m, (await RentedAreasAsync(lease.Id))[seed.SpaceId]);
    }

    [Fact]
    public async Task Extension_ShouldNotChangeBilledArea()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await CreateAsync(seed, [seed.SpaceId], [new(seed.SpaceId, 40m)], canEdit: true);
        lease.Status = LeaseStatus.Active;
        await _context.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_context, lease.Id);
        var newEnd = new DateTime(2031, 6, 30);

        await _harness.CreateService(seed.ReviewerId, KiraTakip.Authorization.PermissionCatalog.Lease.OverrideRate).ExtendAsync(new ExtendLeaseInput(
            lease.Id, newEnd, false, 0, null, null,
            [new LeaseRateOverrideInput(seed.RentChargeTypeId, 1500, CalculationMethod.Fixed, 20)],
            await ExtensionDecisions.ForLeaseAsync(_context, lease.Id, newEnd, [seed.RentChargeTypeId])));

        _context.ChangeTracker.Clear();
        Assert.Equal(40m, (await RentedAreasAsync(lease.Id))[seed.SpaceId]);
    }
}
