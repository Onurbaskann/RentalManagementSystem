using KiraTakip.Models.Enums;
using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;
using Seed = KiraTakip.Tests.LeaseServiceTestHarness.Seed;

namespace KiraTakip.Tests.Integration.Concurrency;

/// <summary>
/// Aynı alan için farklı kiracıların ön tahsisi ile sözleşme taslağı çakışan tarihlerde aynı anda gelir:
/// kök kilidi sıralar, biri kazanır, diğeri doluluk engeli alır.
/// </summary>
[Collection("Database collection")]
public class PreAllocationCreateVsDraftConcurrencyTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const string BlockedByLease = "PreAllocation.BlockedByLease";

    private readonly ConcurrencyTestHarness _h = new(fixture);

    public Task InitializeAsync() => _h.InitializeAsync();

    public Task DisposeAsync() => _h.DisposeAsync();

    [Fact]
    public async Task PreAllocationCreateAndDraft_BothWaitingBehindRootLock_ExactlyOneWins()
    {
        var (seed, preTenant, draftTenant) = await SetupAsync();

        await using var holder = await _h.HoldLocksAsync([], [seed.SpaceId]);
        var create = _h.Start(
            () => _h.CreatePreAllocationAsync(seed.SpaceId, preTenant));
        var draft = _h.Start(
            () => _h.CreateDraftAsync(seed, draftTenant, [seed.SpaceId]));
        Assert.False(await ConcurrencyTestHarness.CompletesWithinAsync(create, ConcurrencyTestHarness.BlockedProbe));
        Assert.False(await ConcurrencyTestHarness.CompletesWithinAsync(draft, ConcurrencyTestHarness.BlockedProbe));

        await holder.ReleaseAsync();
        await AssertExactlyOneWinnerAsync(
            await create.WaitAsync(ConcurrencyTestHarness.CompletionLimit),
            await draft.WaitAsync(ConcurrencyTestHarness.CompletionLimit),
            seed, preTenant, draftTenant);
    }

    [Fact]
    public async Task PreAllocationCreateAndDraft_StartedTogether_ExactlyOneWinsAcrossRounds()
    {
        for (var round = 0; round < 3; round++)
        {
            var (seed, preTenant, draftTenant) = await SetupAsync();

            var outcomes = await _h.RunTogetherAsync(
                () => _h.CreatePreAllocationAsync(seed.SpaceId, preTenant),
                () => _h.CreateDraftAsync(seed, draftTenant, [seed.SpaceId]));

            await AssertExactlyOneWinnerAsync(outcomes[0], outcomes[1], seed, preTenant, draftTenant);
        }
    }

    private async Task<(Seed Seed, int PreTenant, int DraftTenant)> SetupAsync()
    {
        var seed = await _h.SeedAsync(preAllocatable: true);
        var draftTenant = await _h.AddTenantAsync(seed, "d");
        return (seed, seed.TenantId, draftTenant);
    }

    private async Task AssertExactlyOneWinnerAsync(
        RaceOutcome create, RaceOutcome draft, Seed seed, int preTenant, int draftTenant)
    {
        Assert.NotEqual(create.Succeeded, draft.Succeeded);
        if (create.Succeeded)
            Assert.Equal(LeaseErrorCodes.SpaceOccupied, draft.Code);
        else
            Assert.Equal(BlockedByLease, create.Code);

        await using var verify = fixture.CreateContext();
        var activePreAllocations = await verify.PreAllocations.AsNoTracking().CountAsync(item =>
            item.SpaceId == seed.SpaceId && item.TenantId == preTenant && item.Status == PreAllocationStatus.Active);
        var leases = await verify.Leases.IgnoreQueryFilters().CountAsync(lease => lease.TenantId == draftTenant);
        Assert.Equal(create.Succeeded ? 1 : 0, activePreAllocations);
        Assert.Equal(draft.Succeeded ? 1 : 0, leases);
        Assert.Equal(1, activePreAllocations + leases);
    }
}
