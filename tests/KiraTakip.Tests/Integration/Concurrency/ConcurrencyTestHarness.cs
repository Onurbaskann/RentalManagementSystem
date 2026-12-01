using Castle.DynamicProxy;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Spaces;
using KiraTakip.Tests.Integration.SecurityLifecycle;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace KiraTakip.Tests.Integration.Concurrency;

internal sealed record RaceOutcome(bool Succeeded, string? Code);

/// <summary>
/// Gerçek commit/kilit gerektiren eşzamanlılık testlerinin ortak kurulumu: tohum veri commit edilir,
/// test sonunda elle silinir (satır sayıları koşu öncesine döner).
/// </summary>
internal sealed class ConcurrencyTestHarness(DatabaseFixture fixture)
{
    public static readonly DateTime LeaseStart = new(2030, 1, 1);
    public static readonly DateTime LeaseEnd = new(2030, 12, 31);
    public static readonly DateTime HeldStart = new(2030, 3, 1);
    public static readonly DateTime HeldEnd = new(2030, 3, 31);
    public static readonly TimeSpan BlockedProbe = TimeSpan.FromMilliseconds(700);
    public static readonly TimeSpan CompletionLimit = TimeSpan.FromSeconds(30);

    private readonly LifecycleTrash _trash = new();
    private readonly List<Task> _started = [];
    private bool? _originalRentChargeTypeActive;

    public DatabaseFixture Fixture { get; } = fixture;

    public async Task InitializeAsync()
    {
        await _trash.MarkAsync(Fixture);
        await using var ctx = Fixture.CreateContext();
        _originalRentChargeTypeActive = await ctx.ChargeTypes
            .Where(type => type.Code == BorcTipiConsts.Kira)
            .Select(type => (bool?)type.IsActive)
            .SingleOrDefaultAsync();
    }

    public async Task DisposeAsync()
    {
        try
        {
            Task[] pending;
            lock (_started)
                pending = _started.ToArray();
            try
            {
                await Task.WhenAll(pending).WaitAsync(CompletionLimit);
            }
            catch
            {
            }

            try
            {
                await using var ctx = Fixture.CreateContext();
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
            }
            finally
            {
                if (_originalRentChargeTypeActive == false)
                {
                    await using var restore = Fixture.CreateContext();
                    await restore.ChargeTypes.Where(type => type.Code == BorcTipiConsts.Kira)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(type => type.IsActive, false));
                }
            }
        }
        finally
        {
            await _trash.CleanupAsync(Fixture);
        }
    }

    /// <summary>İşi arka planda başlatır ve temizlikte beklenmek üzere izler.</summary>
    public Task<RaceOutcome> Start(Func<Task> action)
    {
        var task = Task.Run(() => CaptureAsync(action));
        lock (_started)
            _started.Add(task);
        return task;
    }

    public async Task<LeaseServiceTestHarness.Seed> SeedAsync(bool preAllocatable = false)
    {
        await using var ctx = Fixture.CreateContext();
        var seed = await new LeaseServiceTestHarness(ctx).SeedAsync(area: 100);
        _trash.UserIds.AddRange([seed.ApplicantId, seed.ReviewerId]);
        _trash.TenantIds.Add(seed.TenantId);
        await TrackSpaceAsync(ctx, seed.SpaceId);
        if (preAllocatable)
        {
            await ctx.Spaces.Where(space => space.Id == seed.SpaceId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(space => space.IsPreAllocatable, true));
        }

        return seed;
    }

    public async Task<int> AddTenantAsync(LeaseServiceTestHarness.Seed seed, string label)
    {
        await using var ctx = Fixture.CreateContext();
        var id = await new LeaseServiceTestHarness(ctx).AddTenantAsync($"{label}{seed.Suffix}");
        _trash.TenantIds.Add(id);
        return id;
    }

    public async Task<int> AddRootAsync(LeaseServiceTestHarness.Seed seed, bool preAllocatable = false)
    {
        await using var ctx = Fixture.CreateContext();
        var space = await new LeaseServiceTestHarness(ctx).AddSpaceAsync(seed, 40);
        await TrackSpaceAsync(ctx, space.Id);
        if (preAllocatable)
        {
            await ctx.Spaces.Where(item => item.Id == space.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.IsPreAllocatable, true));
        }

        return space.Id;
    }

    public async Task<int> AddChildAsync(int parentId, string name)
    {
        await using var ctx = Fixture.CreateContext();
        var parent = await ctx.Spaces.AsNoTracking().SingleAsync(space => space.Id == parentId);
        var child = await SpaceTestSeed.AddChildAsync(ctx, parent, name, 20);
        await TrackSpaceAsync(ctx, child.Id);
        return child.Id;
    }

    public async Task<PreAllocation> AddPreAllocationAsync(int spaceId, int tenantId)
    {
        await using var ctx = Fixture.CreateContext();
        var item = new PreAllocation
        {
            SpaceId = spaceId,
            TenantId = tenantId,
            StartDate = HeldStart,
            EndDate = HeldEnd,
            HoldUntil = TestBusinessClock.Create().Now.AddDays(5)
        };
        ctx.PreAllocations.Add(item);
        await ctx.SaveChangesAsync();
        return item;
    }

    public async Task CreateDraftAsync(
        LeaseServiceTestHarness.Seed seed,
        int tenantId,
        IReadOnlyList<int> spaceIds,
        IReadOnlyList<int>? shownPreAllocationIds = null,
        bool confirmRemoval = false)
    {
        await using var ctx = Fixture.CreateContext();
        var harness = new LeaseServiceTestHarness(ctx);
        var service = Proxy<ILeaseService>(ctx, harness.CreateService(seed.ApplicantId));
        await service.CreateDraftAsync(new CreateLeaseDraftInput(
            spaceIds,
            tenantId,
            LeaseStart,
            LeaseEnd,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Eşzamanlılık testi",
            harness.Rates(seed),
            seed.ApplicantId,
            false,
            shownPreAllocationIds,
            confirmRemoval));
    }

    public async Task CreatePreAllocationAsync(int spaceId, int tenantId)
    {
        await using var ctx = Fixture.CreateContext();
        var clock = TestBusinessClock.Create();
        var service = Proxy<IPreAllocationService>(ctx, new PreAllocationService(
            new PreAllocationRepository(ctx, TestBusinessClock.Create()),
            new LeaseRepository(ctx, TestBusinessClock.Create()),
            new SpaceRepository(ctx, clock),
            new TenantRepository(ctx, TestBusinessClock.Create()),
            new SpaceLockRepository(ctx),
            TestScopes.Global(),
            new DummyCurrentUserContext(),
            clock,
            new UnitOfWork(ctx)));
        await service.CreateAsync(new CreatePreAllocationInput(
            spaceId, tenantId, HeldStart, HeldEnd, clock.Now.AddDays(5)));
    }

    /// <summary>Süre dolumunu <paramref name="at"/> anındaki saatle çalıştırır.</summary>
    public async Task<bool> ExpireAsync(int preAllocationId, DateTimeOffset at)
    {
        await using var ctx = Fixture.CreateContext();
        var service = Proxy<IPreAllocationExpirationService>(ctx, new PreAllocationExpirationService(
            new PreAllocationRepository(ctx, TestBusinessClock.Create()), new SpaceLockRepository(ctx), TestBusinessClock.At(at)));
        return await service.ExpireAsync(preAllocationId);
    }

    public async Task<LockHolder> HoldLocksAsync(IReadOnlyCollection<int> tenantIds, IReadOnlyCollection<int> rootIds)
    {
        var ctx = Fixture.CreateContext();
        var tx = await ctx.Database.BeginTransactionAsync();
        var locks = new SpaceLockRepository(ctx);
        if (tenantIds.Count > 0)
            await locks.AcquireTenantPreAllocationLockAsync(tenantIds);
        if (rootIds.Count > 0)
            await locks.AcquireRootLockAsync(rootIds);
        return new LockHolder(ctx, tx);
    }

    /// <summary>Tüm eylemleri aynı anda başlatır; iş kuralı hatalarını sonuç olarak döndürür.</summary>
    public async Task<RaceOutcome[]> RunTogetherAsync(params Func<Task>[] actions)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = actions.Select(action => Start(async () =>
        {
            await gate.Task;
            await action();
        })).ToArray();
        gate.SetResult();
        return await Task.WhenAll(tasks).WaitAsync(CompletionLimit);
    }

    public static async Task<RaceOutcome> CaptureAsync(Func<Task> action)
    {
        try
        {
            await action();
            return new RaceOutcome(true, null);
        }
        catch (BusinessException ex)
        {
            return new RaceOutcome(false, ex.Code);
        }
    }

    public static async Task<bool> CompletesWithinAsync(Task task, TimeSpan probe)
        => await Task.WhenAny(task, Task.Delay(probe)) == task;

    public static T Proxy<T>(ApplicationDbContext ctx, T target) where T : class
        => new ProxyGenerator().CreateInterfaceProxyWithTarget(
            target,
            new TransactionInterceptor(ctx, NullLogger<TransactionInterceptor>.Instance).ToInterceptor());

    private async Task TrackSpaceAsync(ApplicationDbContext ctx, int spaceId)
    {
        _trash.SpaceIds.Add(spaceId);
        _trash.SpaceTypeIds.Add(await ctx.Spaces.Where(space => space.Id == spaceId)
            .Select(space => space.SpaceTypeId).SingleAsync());
    }
}

internal sealed class LockHolder(ApplicationDbContext context, IDbContextTransaction transaction) : IAsyncDisposable
{
    public ApplicationDbContext Context => context;

    public Task ReleaseAsync() => transaction.CommitAsync();

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        await context.DisposeAsync();
    }
}
