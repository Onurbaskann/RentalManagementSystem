using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;
using Seed = KiraTakip.Tests.LeaseServiceTestHarness.Seed;

namespace KiraTakip.Tests.Integration.Concurrency;

/// <summary>
/// Aynı kökün ata ve torun alanları için iki ayrı kiracının aynı anda açtığı taslaklar: kök kilidi sayesinde
/// biri kazanır, diğeri <c>Lease.SpaceOccupied</c> alır, DB'de yalnız bir taslak kalır (analiz §3.1).
/// </summary>
[Collection("Database collection")]
public class LeaseDraftTreeOverlapConcurrencyTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private readonly ConcurrencyTestHarness _h = new(fixture);

    public Task InitializeAsync() => _h.InitializeAsync();

    public Task DisposeAsync() => _h.DisposeAsync();

    [Fact]
    public async Task Floor1AndOffice101Drafts_BothWaitingBehindRootLock_ExactlyOneWins()
    {
        var (seed, floor, office, tenantA, tenantB) = await SetupAsync();

        await using var holder = await _h.HoldLocksAsync([], [floor]);
        var drafting = _h.Start(
            () => _h.CreateDraftAsync(seed, tenantA, [floor]));
        var officeDraft = _h.Start(
            () => _h.CreateDraftAsync(seed, tenantB, [office]));
        Assert.False(await ConcurrencyTestHarness.CompletesWithinAsync(drafting, ConcurrencyTestHarness.BlockedProbe));
        Assert.False(await ConcurrencyTestHarness.CompletesWithinAsync(officeDraft, ConcurrencyTestHarness.BlockedProbe));

        await holder.ReleaseAsync();
        var outcomes = await Task.WhenAll(drafting, officeDraft).WaitAsync(ConcurrencyTestHarness.CompletionLimit);

        await AssertExactlyOneDraftAsync(outcomes, [tenantA, tenantB], [floor, office]);
    }

    [Fact]
    public async Task Floor1AndOffice101Drafts_StartedTogether_ExactlyOneWinsAcrossRounds()
    {
        for (var round = 0; round < 3; round++)
        {
            var (seed, floor, office, tenantA, tenantB) = await SetupAsync();

            var outcomes = await _h.RunTogetherAsync(
                () => _h.CreateDraftAsync(seed, tenantA, [floor]),
                () => _h.CreateDraftAsync(seed, tenantB, [office]));

            await AssertExactlyOneDraftAsync(outcomes, [tenantA, tenantB], [floor, office]);
        }
    }

    private async Task<(Seed Seed, int Floor, int Office, int TenantA, int TenantB)> SetupAsync()
    {
        var seed = await _h.SeedAsync();
        var office = await _h.AddChildAsync(seed.SpaceId, "Ofis 101");
        var tenantB = await _h.AddTenantAsync(seed, "b");
        return (seed, seed.SpaceId, office, seed.TenantId, tenantB);
    }

    private async Task AssertExactlyOneDraftAsync(
        RaceOutcome[] outcomes, int[] tenantIds, int[] spaceIds)
    {
        var winners = outcomes.Count(outcome => outcome.Succeeded);
        var loser = Assert.Single(outcomes, outcome => !outcome.Succeeded);
        Assert.Equal(1, winners);
        Assert.Equal(LeaseErrorCodes.SpaceOccupied, loser.Code);

        await using var verify = fixture.CreateContext();
        Assert.Equal(1, await verify.Leases.IgnoreQueryFilters().CountAsync(lease => tenantIds.Contains(lease.TenantId)));
        Assert.Equal(1, await verify.LeaseAreas.IgnoreQueryFilters().CountAsync(area => spaceIds.Contains(area.SpaceId)));
    }
}
