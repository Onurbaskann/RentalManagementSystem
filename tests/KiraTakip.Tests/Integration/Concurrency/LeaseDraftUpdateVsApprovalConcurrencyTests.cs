using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Leases;
using Microsoft.EntityFrameworkCore;
using Seed = KiraTakip.Tests.LeaseServiceTestHarness.Seed;

namespace KiraTakip.Tests.Integration.Concurrency;

/// <summary>
/// Taslak güncellemesi ile onayın yarışı (Codex F2B-01): güncelleme kilit öncesi kontrolü geçip kilitte beklerken
/// sözleşme onaylanırsa, güncelleme kilit sonrası durumu yeniden okuyup reddedilmeli; başlık değişmese bile
/// güncelleme sözleşme RowVersion'ını değiştirmeli ve eski sürümle onay reddedilmeli.
/// </summary>
[Collection("Database collection")]
public class LeaseDraftUpdateVsApprovalConcurrencyTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private readonly ConcurrencyTestHarness _h = new(fixture);

    public Task InitializeAsync() => _h.InitializeAsync();

    public Task DisposeAsync() => _h.DisposeAsync();

    [Fact]
    public async Task UpdateToMultiSpace_WaitingOnTenantLock_WhileLeaseApproved_IsRejected()
    {
        var (seed, spaceA, spaceB) = await SetupAsync();
        var (leaseId, rowVersion) = await LoadLeaseAsync(seed.TenantId);

        await using (var holder = await _h.HoldLocksAsync([seed.TenantId], []))
        {
            var update = _h.Start(() => UpdateAsync(seed, leaseId, rowVersion, [spaceA, spaceB]));
            Assert.False(await ConcurrencyTestHarness.CompletesWithinAsync(update, ConcurrencyTestHarness.BlockedProbe));

            await ApproveDirectlyAsync(leaseId);
            await holder.ReleaseAsync();

            var outcome = await update.WaitAsync(ConcurrencyTestHarness.CompletionLimit);
            Assert.False(outcome.Succeeded);
            Assert.Equal("Lease.ConcurrencyConflict", outcome.Code);
        }

        await using var verify = fixture.CreateContext();
        Assert.Equal(
            [spaceA],
            await verify.LeaseAreas.Where(area => area.LeaseId == leaseId).Select(area => area.SpaceId).ToListAsync());
        Assert.Equal(LeaseStatus.Active, await verify.Leases.Where(l => l.Id == leaseId).Select(l => l.Status).SingleAsync());
    }

    [Fact]
    public async Task UpdateMovingToOtherRoot_StillWaitsOnCurrentRootLock()
    {
        var (seed, spaceA, spaceB) = await SetupAsync();
        var (leaseId, rowVersion) = await LoadLeaseAsync(seed.TenantId);

        await using var holder = await _h.HoldLocksAsync([], [spaceA]);
        var update = _h.Start(() => UpdateAsync(seed, leaseId, rowVersion, [spaceB]));
        Assert.False(await ConcurrencyTestHarness.CompletesWithinAsync(update, ConcurrencyTestHarness.BlockedProbe));

        await holder.ReleaseAsync();
        var outcome = await update.WaitAsync(ConcurrencyTestHarness.CompletionLimit);
        Assert.True(outcome.Succeeded, outcome.Code);
    }

    [Fact]
    public async Task UpdateChangingOnlySpaces_BumpsRowVersion_SoStaleApprovalIsRejected()
    {
        var (seed, spaceA, spaceB) = await SetupAsync();
        var (leaseId, rowVersion) = await LoadLeaseAsync(seed.TenantId);

        await UpdateAsync(seed, leaseId, rowVersion, [spaceA, spaceB]);
        var (_, updatedRowVersion) = await LoadLeaseAsync(seed.TenantId);
        Assert.False(updatedRowVersion.SequenceEqual(rowVersion));

        var approval = await ConcurrencyTestHarness.CaptureAsync(async () =>
        {
            await using var ctx = fixture.CreateContext();
            var service = ConcurrencyTestHarness.Proxy<ILeaseService>(
                ctx, new LeaseServiceTestHarness(ctx).CreateService(seed.ReviewerId));
            await service.ApproveAsync(new ApproveLeaseInput(leaseId, "Onaylandı", rowVersion, seed.ReviewerId));
        });
        Assert.False(approval.Succeeded);
        Assert.Equal("Lease.ConcurrencyConflict", approval.Code);
    }

    private async Task<(Seed Seed, int SpaceA, int SpaceB)> SetupAsync()
    {
        var seed = await _h.SeedAsync();
        var spaceB = await _h.AddRootAsync(seed);
        await _h.CreateDraftAsync(seed, seed.TenantId, [seed.SpaceId]);
        await using var ctx = fixture.CreateContext();
        await ctx.Leases.Where(lease => lease.TenantId == seed.TenantId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(lease => lease.CreatedBy, seed.ApplicantId));
        return (seed, seed.SpaceId, spaceB);
    }

    private async Task<(int LeaseId, byte[] RowVersion)> LoadLeaseAsync(int tenantId)
    {
        await using var ctx = fixture.CreateContext();
        var lease = await ctx.Leases.AsNoTracking().SingleAsync(item => item.TenantId == tenantId);
        return (lease.Id, lease.RowVersion);
    }

    private async Task UpdateAsync(Seed seed, int leaseId, byte[] rowVersion, IReadOnlyList<int> spaceIds)
    {
        await using var ctx = fixture.CreateContext();
        var harness = new LeaseServiceTestHarness(ctx);
        var service = ConcurrencyTestHarness.Proxy<ILeaseService>(ctx, harness.CreateService(seed.ApplicantId));
        await service.UpdateDraftAsync(new UpdateLeaseDraftInput(
            leaseId,
            spaceIds,
            seed.TenantId,
            ConcurrencyTestHarness.LeaseStart,
            ConcurrencyTestHarness.LeaseEnd,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Eşzamanlılık testi",
            harness.Rates(seed),
            rowVersion,
            seed.ApplicantId));
    }

    /// <summary>Onayın DB etkisini taklit eder (durum + RowVersion); tahakkuk/belge üretmez, temizlik kapsamı dışına taşmaz.</summary>
    private async Task ApproveDirectlyAsync(int leaseId)
    {
        await using var ctx = fixture.CreateContext();
        await ctx.Leases.Where(lease => lease.Id == leaseId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(lease => lease.Status, LeaseStatus.Active));
    }
}
