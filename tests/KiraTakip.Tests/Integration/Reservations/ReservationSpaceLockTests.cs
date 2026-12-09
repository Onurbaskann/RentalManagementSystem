using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Models.Dtos.Reservation;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Reservations;
using KiraTakip.Tests.Integration.Spaces;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Reservations;

[Collection("Database collection")]
public class ReservationSpaceLockTests(DatabaseFixture fixture)
{
    private const string Created = "created";
    private const string Deactivated = "deactivated";
    private static readonly TimeSpan BlockedProbe = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan CompletionLimit = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task CreateRequest_WaitingBehindAncestorDeactivation_IsRejectedAfterRecheck()
    {
        var seed = await SeedAsync();
        try
        {
            await using var blocker = fixture.CreateContext();
            await using var blockerTx = await blocker.Database.BeginTransactionAsync();
            await new SpaceLockRepository(blocker).AcquireRootLockAsync([seed.RootId]);

            var create = CreateRequestAsync(seed, Task.CompletedTask);
            Assert.False(await Task.WhenAny(create, Task.Delay(BlockedProbe)) == create);

            await blocker.Spaces
                .Where(space => space.Path.StartsWith(seed.RootPath))
                .ExecuteUpdateAsync(setters => setters.SetProperty(space => space.IsActive, false));
            await blockerTx.CommitAsync();

            Assert.Equal("RESERVATION_SPACE_NOT_RESERVABLE", await create);
            await using var verify = fixture.CreateContext();
            Assert.False(await verify.Reservations.AnyAsync(reservation => reservation.SpaceId == seed.ChildId));
        }
        finally
        {
            await CleanupAsync(seed);
        }
    }

    [Fact]
    public async Task ParallelCreateRequestAndAncestorDeactivation_NeverLeavesOpenReservationOnInactiveSpace()
    {
        for (var round = 0; round < 3; round++)
        {
            var seed = await SeedAsync();
            try
            {
                var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var create = CreateRequestAsync(seed, start.Task);
                var deactivate = DeactivateAsync(seed.RootId, start.Task);
                start.SetResult();
                var results = await Task.WhenAll(create, deactivate).WaitAsync(CompletionLimit);

                var (createResult, deactivateResult) = (results[0], results[1]);
                Assert.True(createResult == Created ^ deactivateResult == Deactivated);

                await using var verify = fixture.CreateContext();
                var childActive = await verify.Spaces.AsNoTracking()
                    .Where(space => space.Id == seed.ChildId)
                    .Select(space => space.IsActive)
                    .SingleAsync();
                var hasReservation = await verify.Reservations.AnyAsync(reservation => reservation.SpaceId == seed.ChildId);
                if (createResult == Created)
                {
                    Assert.True(childActive);
                    Assert.True(hasReservation);
                    Assert.NotEqual(Deactivated, deactivateResult);
                }
                else
                {
                    Assert.False(childActive);
                    Assert.False(hasReservation);
                    Assert.Equal("RESERVATION_SPACE_NOT_RESERVABLE", createResult);
                }
            }
            finally
            {
                await CleanupAsync(seed);
            }
        }
    }

    [Fact]
    public void LockedSpaceCheck_DifferentSpace_ThrowsStaleVersionConflict()
    {
        ReservationService.EnsureLockedSpaceUnchanged(5, 5);

        var exception = Assert.Throws<BusinessException>(() => ReservationService.EnsureLockedSpaceUnchanged(5, 6));

        Assert.Equal("RESERVATION_STALE_VERSION", exception.Code);
    }

    [Fact]
    public async Task Reject_WaitingBehindRootExclusive_HasNotYetTakenSpaceLock()
    {
        var seed = await SeedAsync();
        try
        {
            int reservationId;
            byte[] rowVersion;
            await using (var setup = fixture.CreateContext())
            {
                var begin = DateTime.Today.AddDays(5).AddHours(10);
                var reservation = new Reservation
                {
                    ReservationNo = $"LK-{Guid.NewGuid():N}"[..20],
                    SpaceId = seed.ChildId,
                    ChargeTypeId = seed.ChargeTypeId,
                    TenantId = seed.TenantId,
                    StartDate = begin,
                    EndDate = begin.AddHours(1),
                    TotalDurationMinutes = 60,
                    Status = ReservationStatus.PendingApproval,
                    Title = "Kilit sırası"
                };
                setup.Reservations.Add(reservation);
                await setup.SaveChangesAsync();
                reservationId = reservation.Id;
                rowVersion = reservation.RowVersion.ToArray();
            }

            await using var blocker = fixture.CreateContext();
            await using var blockerTx = await blocker.Database.BeginTransactionAsync();
            await new SpaceLockRepository(blocker).AcquireRootLockAsync([seed.RootId]);

            await using var rejectCtx = fixture.CreateContext();
            await using var rejectTx = await rejectCtx.Database.BeginTransactionAsync();
            var scope = TestScopes.Global();
            var service = new ReservationService(
                new ReservationRepository(rejectCtx), null!, null!, null!, null!,
                ReservationBusinessRulesTestFactory.Create(DateTimeOffset.UtcNow, null, scope),
                scope, null!, new UnitOfWork(rejectCtx), new EfCoreConcurrencyViolationDetector(),
                new SpaceLockRepository(rejectCtx));
            var reject = service.RejectAsync(new RejectReservationInput(reservationId, "Sıra testi", rowVersion, seed.UserId));
            Assert.False(await Task.WhenAny(reject, Task.Delay(BlockedProbe)) == reject);

            await using var probe = fixture.CreateContext();
            await using var probeTx = await probe.Database.BeginTransactionAsync();
            var spaceLock = new ReservationRepository(probe).AcquireSpaceDecisionLockAsync(seed.ChildId);
            Assert.True(await Task.WhenAny(spaceLock, Task.Delay(TimeSpan.FromSeconds(5))) == spaceLock);
            await spaceLock;
            await probeTx.RollbackAsync();

            await blockerTx.CommitAsync();
            await reject.WaitAsync(CompletionLimit);
            await rejectTx.CommitAsync();
        }
        finally
        {
            await CleanupAsync(seed);
        }
    }

    private async Task<string> CreateRequestAsync(ReservationLockSeed seed, Task start)
    {
        await start;
        await using var ctx = fixture.CreateContext();
        await using var tx = await ctx.Database.BeginTransactionAsync();
        var scope = TestScopes.Global();
        var service = new ReservationService(
            new ReservationRepository(ctx),
            new ReservationRateOverrideRepository(ctx),
            new ChargeRepository(ctx),
            new ChargeTypeRepository(ctx),
            new TenantRepository(ctx, TestBusinessClock.Create()),
            ReservationBusinessRulesTestFactory.Create(DateTimeOffset.UtcNow, null, scope),
            scope,
            new InternalUserContext(),
            new UnitOfWork(ctx),
            new EfCoreConcurrencyViolationDetector(),
            new SpaceLockRepository(ctx));
        var begin = DateTime.Today.AddDays(3).AddHours(10);
        try
        {
            await service.CreateRequestAsync(new CreateReservationRequestInput(
                seed.ChildId, seed.TenantId, begin, begin.AddHours(1), "Kilit testi", null, null, null, [], false,
                seed.UserId, "Kilit Testi", "kilit@test.local"));
            await tx.CommitAsync();
            return Created;
        }
        catch (BusinessException exception)
        {
            await tx.RollbackAsync();
            return exception.Code ?? "business-error";
        }
    }

    private async Task<string> DeactivateAsync(int rootId, Task start)
    {
        await start;
        await using var ctx = fixture.CreateContext();
        try
        {
            await new SpaceTestServices(ctx).Spaces.DeactivateAsync(new DeactivateSpaceInput(rootId));
            return Deactivated;
        }
        catch (BusinessException exception)
        {
            return exception.Code ?? "business-error";
        }
    }

    private async Task<ReservationLockSeed> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        await using var ctx = fixture.CreateContext();
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"RK-{suffix}", Name = $"Kilit Kiracısı {suffix}" };
        var chargeType = new ChargeType
        {
            Name = $"Kilit Borç Tipi {suffix}",
            Code = $"RLK_{suffix}",
            IsActive = true,
            Behavior = ChargeTypeBehavior.ReservationSpecific
        };
        ctx.AddRange(tenant, chargeType);
        await ctx.SaveChangesAsync();

        var root = await SpaceTestSeed.AddRootAsync(ctx, $"Kilit Kök {suffix}");
        var child = await SpaceTestSeed.AddChildAsync(ctx, root, $"Kilit Salon {suffix}", 20m);
        child.Usage = SpaceUsage.Reservable;
        ctx.RezervasyonTarifeler.Add(new ReservationRateOverride
        {
            SpaceId = child.Id,
            ChargeTypeId = chargeType.Id,
            BillingPeriodMinutes = 60,
            PeriodRate = 100m
        });
        await ctx.SaveChangesAsync();

        var userId = await ctx.Users.Select(user => user.Id).FirstAsync();
        return new ReservationLockSeed(root.Id, root.Path, child.Id, tenant.Id, chargeType.Id, userId);
    }

    private async Task CleanupAsync(ReservationLockSeed seed)
    {
        await using var ctx = fixture.CreateContext();
        var spaceIds = await ctx.Spaces.IgnoreQueryFilters()
            .Where(space => space.Path.StartsWith(seed.RootPath)).Select(space => space.Id).ToListAsync();
        var typeIds = await ctx.Spaces.IgnoreQueryFilters()
            .Where(space => spaceIds.Contains(space.Id)).Select(space => space.SpaceTypeId).ToListAsync();
        await ctx.Reservations.IgnoreQueryFilters().Where(item => spaceIds.Contains(item.SpaceId)).ExecuteDeleteAsync();
        await ctx.RezervasyonTarifeler.IgnoreQueryFilters().Where(item => spaceIds.Contains(item.SpaceId)).ExecuteDeleteAsync();
        await ctx.SpaceHistories.IgnoreQueryFilters().Where(item => spaceIds.Contains(item.SpaceId)).ExecuteDeleteAsync();
        await ctx.Spaces.IgnoreQueryFilters().Where(space => spaceIds.Contains(space.Id)).ExecuteDeleteAsync();
        await ctx.SpaceTypes.IgnoreQueryFilters().Where(type => typeIds.Contains(type.Id)).ExecuteDeleteAsync();
        var categoryIds = await TestTenantCategory.IdsOfAsync(ctx, [seed.TenantId]);
        await ctx.Tenants.IgnoreQueryFilters().Where(tenant => tenant.Id == seed.TenantId).ExecuteDeleteAsync();
        await ctx.ChargeTypes.IgnoreQueryFilters().Where(type => type.Id == seed.ChargeTypeId).ExecuteDeleteAsync();
        await TestTenantCategory.DeleteAsync(ctx, categoryIds);
    }

    private sealed record ReservationLockSeed(
        int RootId,
        string RootPath,
        int ChildId,
        int TenantId,
        int ChargeTypeId,
        string UserId);

    private sealed class InternalUserContext : ICurrentUserContext
    {
        public string? UserId => "kilit-test";
        public UserType? UserType => KiraTakip.Models.Enums.UserType.Internal;
        public int? TenantId => null;
        public bool IsKiraciUser => false;
        public bool IsSuperAdmin => false;
    }
}
