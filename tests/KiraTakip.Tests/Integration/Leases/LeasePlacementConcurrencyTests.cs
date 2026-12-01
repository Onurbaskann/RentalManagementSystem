using Castle.DynamicProxy;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Tests.Integration.SecurityLifecycle;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace KiraTakip.Tests;

/// <summary>
/// Kök kilidini başka oturum tutarken başlayan taslak işlemleri kilitten sonra durumu yeniden doğrular.
/// Gerçek commit/kilit sınandığı için tohum veri commit edilir ve test sonunda silinir.
/// </summary>
[Collection("Database collection")]
public class LeasePlacementConcurrencyTests : IAsyncLifetime
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 12, 31);
    private static readonly TimeSpan BlockedProbe = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan CompletionLimit = TimeSpan.FromSeconds(30);

    private readonly DatabaseFixture _fixture;
    private readonly LifecycleTrash _trash = new();
    private bool? _originalRentChargeTypeActive;

    public LeasePlacementConcurrencyTests(DatabaseFixture fixture) => _fixture = fixture;

    public async Task InitializeAsync()
    {
        await _trash.MarkAsync(_fixture);
        await using var ctx = _fixture.CreateContext();
        _originalRentChargeTypeActive = await ctx.ChargeTypes
            .Where(type => type.Code == BorcTipiConsts.Kira)
            .Select(type => (bool?)type.IsActive)
            .SingleOrDefaultAsync();
    }

    public async Task DisposeAsync()
    {
        try
        {
            await using var ctx = _fixture.CreateContext();
            await ctx.PreAllocations.IgnoreQueryFilters()
                .Where(item => _trash.TenantIds.Contains(item.TenantId)).ExecuteDeleteAsync();
            await ctx.SozlesmeIncelemeGecmisleri.IgnoreQueryFilters()
                .Where(item => _trash.UserIds.Contains(item.ActorUserId)).ExecuteDeleteAsync();
            var leaseIds = await ctx.Leases.IgnoreQueryFilters()
                .Where(lease => _trash.TenantIds.Contains(lease.TenantId)).Select(lease => lease.Id).ToListAsync();
            await ctx.SozlesmeIslemGecmisleri.IgnoreQueryFilters()
                .Where(item => leaseIds.Contains(item.LeaseId)).ExecuteDeleteAsync();
            await ctx.SozlesmeTarifeler.IgnoreQueryFilters()
                .Where(item => leaseIds.Contains(item.LeaseId)).ExecuteDeleteAsync();
            await ctx.LeaseAreas.IgnoreQueryFilters()
                .Where(item => leaseIds.Contains(item.LeaseId)).ExecuteDeleteAsync();
            await ctx.Leases.IgnoreQueryFilters().Where(lease => leaseIds.Contains(lease.Id)).ExecuteDeleteAsync();
            await ctx.LeaseGroups.IgnoreQueryFilters()
                .Where(group => _trash.SpaceIds.Contains(group.SpaceId)).ExecuteDeleteAsync();
            if (_originalRentChargeTypeActive == false)
            {
                await ctx.ChargeTypes.Where(type => type.Code == BorcTipiConsts.Kira)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(type => type.IsActive, false));
            }
        }
        finally
        {
            await _trash.CleanupAsync(_fixture);
        }
    }

    [Fact]
    public async Task CreateDraft_WaitingBehindSpaceDeactivation_IsRejectedAfterRecheckAndWritesNothing()
    {
        await using var setup = _fixture.CreateContext();
        var harness = new LeaseServiceTestHarness(setup);
        var seed = await harness.SeedAsync(area: 50);
        Track(seed);
        _trash.SpaceTypeIds.Add(await setup.Spaces.Where(s => s.Id == seed.SpaceId).Select(s => s.SpaceTypeId).SingleAsync());

        await using var blocker = _fixture.CreateContext();
        await using var blockerTx = await blocker.Database.BeginTransactionAsync();
        await new SpaceLockRepository(blocker).AcquireRootLockAsync([seed.SpaceId]);

        var create = Task.Run(async () =>
        {
            await using var ctx = _fixture.CreateContext();
            var service = Proxy<ILeaseService>(ctx, new LeaseServiceTestHarness(ctx).CreateService(seed.ApplicantId));
            var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => service.CreateDraftAsync(
                new CreateLeaseDraftInput(
                    [seed.SpaceId],
                    seed.TenantId,
                    Start,
                    End,
                    DueDateRuleType.FixedDayOfMonth,
                    10,
                    "Kilit testi",
                    harness.Rates(seed),
                    seed.ApplicantId)));
            return ex.Code;
        });
        Assert.False(await Task.WhenAny(create, Task.Delay(BlockedProbe)) == create);

        await blocker.Spaces
            .Where(space => space.Id == seed.SpaceId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(space => space.IsActive, false));
        await blockerTx.CommitAsync();

        Assert.Equal("Lease.SpaceNotActive", await create.WaitAsync(CompletionLimit));
        await using var verify = _fixture.CreateContext();
        Assert.False(await verify.Leases.IgnoreQueryFilters().AnyAsync(lease => lease.TenantId == seed.TenantId));
        Assert.False(await verify.LeaseAreas.IgnoreQueryFilters().AnyAsync(area => area.SpaceId == seed.SpaceId));
    }

    [Fact]
    public async Task ResubmitGroup_MemberTenantChangedWhileWaiting_StopsAndKeepsPreAllocationActive()
    {
        await using var setup = _fixture.CreateContext();
        var harness = new LeaseServiceTestHarness(setup);
        var seed = await harness.SeedAsync(area: 60, isShared: true);
        Track(seed);
        var tenantB = await harness.AddTenantAsync($"b{seed.Suffix}");
        var tenantC = await harness.AddTenantAsync($"c{seed.Suffix}");
        _trash.TenantIds.AddRange([tenantB, tenantC]);
        var other = await harness.AddSpaceAsync(seed, 30);
        _trash.SpaceIds.Add(other.Id);
        _trash.SpaceTypeIds.AddRange(await setup.Spaces
            .Where(space => space.Id == seed.SpaceId || space.Id == other.Id)
            .Select(space => space.SpaceTypeId).ToListAsync());

        var groupService = Proxy<ILeaseGroupService>(setup, harness.CreateGroupService(seed.ApplicantId));
        var group = await groupService.CreateGroupAsync(new CreateLeaseGroupInput(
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
            seed.ApplicantId));
        await setup.LeaseGroups.Where(item => item.Id == group.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.CreatedBy, seed.ApplicantId));
        await setup.Leases.Where(lease => lease.LeaseGroupId == group.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(lease => lease.CreatedBy, seed.ApplicantId));
        await setup.Leases.Where(lease => lease.LeaseGroupId == group.Id && lease.TenantId == seed.TenantId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(lease => lease.Status, LeaseStatus.RevisionRequested));
        var pre = new KiraTakip.Models.Entities.PreAllocation
        {
            SpaceId = other.Id,
            TenantId = seed.TenantId,
            StartDate = new DateTime(2030, 3, 1),
            EndDate = new DateTime(2030, 3, 31),
            HoldUntil = DateTime.UtcNow.AddDays(30)
        };
        setup.PreAllocations.Add(pre);
        await setup.SaveChangesAsync();
        var groupVersion = await setup.LeaseGroups.AsNoTracking()
            .Where(item => item.Id == group.Id)
            .Select(item => item.RowVersion)
            .SingleAsync();

        await using var blocker = _fixture.CreateContext();
        await using var blockerTx = await blocker.Database.BeginTransactionAsync();
        await new SpaceLockRepository(blocker).AcquireRootLockAsync([seed.SpaceId]);

        var resubmit = Task.Run(async () =>
        {
            await using var ctx = _fixture.CreateContext();
            var service = Proxy<ILeaseGroupService>(
                ctx, new LeaseServiceTestHarness(ctx).CreateGroupService(seed.ApplicantId));
            var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => service.ResubmitGroupAsync(
                new ResubmitLeaseGroupInput(group.Id, groupVersion, null, seed.ApplicantId, [pre.Id], true)));
            return ex.Code;
        });
        Assert.False(await Task.WhenAny(resubmit, Task.Delay(BlockedProbe)) == resubmit);

        await blocker.Leases
            .Where(lease => lease.LeaseGroupId == group.Id && lease.TenantId == tenantB)
            .ExecuteUpdateAsync(setters => setters.SetProperty(lease => lease.TenantId, tenantC));
        await blockerTx.CommitAsync();

        Assert.Equal("Lease.ConcurrencyConflict", await resubmit.WaitAsync(CompletionLimit));
        await using var verify = _fixture.CreateContext();
        var stored = await verify.PreAllocations.AsNoTracking().SingleAsync(item => item.Id == pre.Id);
        Assert.Equal(PreAllocationStatus.Active, stored.Status);
        Assert.Equal(
            LeaseStatus.RevisionRequested,
            await verify.Leases.AsNoTracking()
                .Where(lease => lease.LeaseGroupId == group.Id && lease.TenantId == seed.TenantId)
                .Select(lease => lease.Status).SingleAsync());
    }

    private void Track(LeaseServiceTestHarness.Seed seed)
    {
        _trash.UserIds.AddRange([seed.ApplicantId, seed.ReviewerId]);
        _trash.TenantIds.Add(seed.TenantId);
        _trash.SpaceIds.Add(seed.SpaceId);
    }

    private static T Proxy<T>(ApplicationDbContext ctx, T target) where T : class
        => new ProxyGenerator().CreateInterfaceProxyWithTarget(
            target,
            new TransactionInterceptor(ctx, NullLogger<TransactionInterceptor>.Instance).ToInterceptor());
}
