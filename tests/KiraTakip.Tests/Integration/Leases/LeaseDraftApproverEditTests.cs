using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class LeaseDraftApproverEditTests : IDisposable
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 12, 31);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly LeaseServiceTestHarness _harness;

    public LeaseDraftApproverEditTests(DatabaseFixture fixture)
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
    public async Task UpdateDraft_ApproverNotOwner_DraftStatus_Updates()
    {
        var seed = await _harness.SeedAsync();
        var lease = await _harness.CreateDraftAsync(seed, Start, End);

        await _harness.CreateService(seed.ReviewerId, PermissionCatalog.Lease.Approve)
            .UpdateDraftAsync(Update(seed, lease, seed.ReviewerId, "Onaylayıcı düzeltti"));

        _context.ChangeTracker.Clear();
        var updated = await _context.Leases.AsNoTracking().SingleAsync(item => item.Id == lease.Id);
        Assert.Equal("Onaylayıcı düzeltti", updated.Description);
        var lastReview = await _context.SozlesmeIncelemeGecmisleri.AsNoTracking()
            .Where(review => review.LeaseId == lease.Id)
            .OrderByDescending(review => review.Id)
            .FirstAsync();
        Assert.Equal(LeaseReviewActionType.DraftUpdated, lastReview.ActionType);
        Assert.Equal(seed.ReviewerId, lastReview.ActorUserId);
    }

    [Fact]
    public async Task UpdateDraft_NotOwnerWithoutApprove_Forbidden()
    {
        var seed = await _harness.SeedAsync();
        var lease = await _harness.CreateDraftAsync(seed, Start, End);

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            _harness.CreateService(seed.ReviewerId, PermissionCatalog.Lease.UpdateDraft)
                .UpdateDraftAsync(Update(seed, lease, seed.ReviewerId, "Yetkisiz")));

        Assert.Equal(ErrorType.Forbidden, exception.ErrorType);
        Assert.Equal("Lease.NotApplicationOwner", exception.Code);
    }

    [Fact]
    public async Task UpdateDraft_ApproverNotOwner_RevisionRequested_Rejected()
    {
        var seed = await _harness.SeedAsync();
        var lease = await _harness.CreateDraftAsync(seed, Start, End);
        await _harness.CreateService(seed.ReviewerId).RequestRevisionAsync(new RequestLeaseRevisionInput(
            lease.Id, "Düzeltin", lease.RowVersion, seed.ReviewerId));
        await _context.Entry(lease).ReloadAsync();
        var approverService = _harness.CreateService(seed.ReviewerId, PermissionCatalog.Lease.Approve);

        var update = await Assert.ThrowsAsync<BusinessException>(() =>
            approverService.UpdateDraftAsync(Update(seed, lease, seed.ReviewerId, "Revizyonda")));
        var resubmit = await Assert.ThrowsAsync<BusinessException>(() =>
            approverService.ResubmitRevisionAsync(new ResubmitLeaseRevisionInput(
                lease.Id, [seed.SpaceId], seed.TenantId, Start, End,
                DueDateRuleType.FixedDayOfMonth, 10, "Revizyonda", _harness.Rates(seed),
                "Gönder", lease.RowVersion, seed.ReviewerId)));

        Assert.Equal("Lease.InvalidDraftStatus", update.Code);
        Assert.Equal("Lease.NotApplicationOwner", resubmit.Code);
    }

    [Fact]
    public async Task UpdateDraft_OwnerWithoutApprove_StillUpdates()
    {
        var seed = await _harness.SeedAsync();
        var lease = await _harness.CreateDraftAsync(seed, Start, End);

        await _harness.CreateService(seed.ApplicantId)
            .UpdateDraftAsync(Update(seed, lease, seed.ApplicantId, "Sahip düzeltti"));

        _context.ChangeTracker.Clear();
        var updated = await _context.Leases.AsNoTracking().SingleAsync(item => item.Id == lease.Id);
        Assert.Equal("Sahip düzeltti", updated.Description);
    }

    private UpdateLeaseDraftInput Update(LeaseServiceTestHarness.Seed seed, Lease lease, string actorUserId, string description)
        => new(
            lease.Id,
            [seed.SpaceId],
            seed.TenantId,
            Start,
            End,
            DueDateRuleType.FixedDayOfMonth,
            10,
            description,
            _harness.Rates(seed),
            lease.RowVersion,
            actorUserId);
}
