using KiraTakip.Models.Enums;
using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;
using Seed = KiraTakip.Tests.LeaseServiceTestHarness.Seed;

namespace KiraTakip.Tests.Integration.Concurrency;

/// <summary>
/// Taslak, kiracının başka kökteki ön tahsisini kaldırmak isterken süre dolumu aynı kaydı Expired yapmaya çalışır.
/// Kiracı kilidi ikisini sıralar: biri kazanır, son durum tutarlıdır (Removed ya da Expired; ikisi birden değil).
/// </summary>
[Collection("Database collection")]
public class LeaseDraftPreAllocationExpiryConcurrencyTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan ElapsedAfter = TimeSpan.FromDays(10);

    private readonly ConcurrencyTestHarness _h = new(fixture);

    public Task InitializeAsync() => _h.InitializeAsync();

    public Task DisposeAsync() => _h.DisposeAsync();

    [Fact]
    public async Task Draft_WaitingBehindTenantLockWhilePreAllocationExpires_StopsWithListChangedAndWritesNothing()
    {
        var (seed, preAllocationId) = await SetupAsync();

        await using var holder = await _h.HoldLocksAsync([seed.TenantId], []);
        var draft = _h.Start(
            () => _h.CreateDraftAsync(seed, seed.TenantId, [seed.SpaceId], [preAllocationId], true));
        Assert.False(await ConcurrencyTestHarness.CompletesWithinAsync(draft, ConcurrencyTestHarness.BlockedProbe));

        await holder.Context.PreAllocations
            .Where(item => item.Id == preAllocationId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, PreAllocationStatus.Expired));
        await holder.ReleaseAsync();

        var outcome = await draft.WaitAsync(ConcurrencyTestHarness.CompletionLimit);
        Assert.False(outcome.Succeeded);
        Assert.Equal(LeaseErrorCodes.PreAllocationListChanged, outcome.Code);
        await AssertConsistentAsync(seed, preAllocationId, draftSucceeded: false, expireSucceeded: true);
    }

    [Fact]
    public async Task DraftAndExpiry_StartedTogether_LeaveConsistentFinalStateAcrossRounds()
    {
        for (var round = 0; round < 3; round++)
        {
            var (seed, preAllocationId) = await SetupAsync();
            var elapsedAt = DateTimeOffset.UtcNow.Add(ElapsedAfter);
            var expired = false;

            var outcomes = await _h.RunTogetherAsync(
                () => _h.CreateDraftAsync(seed, seed.TenantId, [seed.SpaceId], [preAllocationId], true),
                async () => expired = await _h.ExpireAsync(preAllocationId, elapsedAt));

            var draft = outcomes[0];
            Assert.True(outcomes[1].Succeeded);
            if (draft.Succeeded)
            {
                Assert.False(expired);
            }
            else
            {
                Assert.Equal(LeaseErrorCodes.PreAllocationListChanged, draft.Code);
                Assert.True(expired);
            }

            await AssertConsistentAsync(seed, preAllocationId, draft.Succeeded, expired);
        }
    }

    private async Task<(Seed Seed, int PreAllocationId)> SetupAsync()
    {
        var seed = await _h.SeedAsync();
        var otherRoot = await _h.AddRootAsync(seed);
        var preAllocation = await _h.AddPreAllocationAsync(otherRoot, seed.TenantId);
        return (seed, preAllocation.Id);
    }

    private async Task AssertConsistentAsync(Seed seed, int preAllocationId, bool draftSucceeded, bool expireSucceeded)
    {
        Assert.NotEqual(draftSucceeded, expireSucceeded);

        await using var verify = fixture.CreateContext();
        var stored = await verify.PreAllocations.AsNoTracking().SingleAsync(item => item.Id == preAllocationId);
        var leaseCount = await verify.Leases.IgnoreQueryFilters().CountAsync(lease => lease.TenantId == seed.TenantId);
        if (draftSucceeded)
        {
            Assert.Equal(PreAllocationStatus.Removed, stored.Status);
            Assert.Equal(1, leaseCount);
        }
        else
        {
            Assert.Equal(PreAllocationStatus.Expired, stored.Status);
            Assert.Equal(0, leaseCount);
            Assert.False(await verify.LeaseAreas.IgnoreQueryFilters().AnyAsync(area => area.SpaceId == seed.SpaceId));
        }
    }
}
