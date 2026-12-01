using KiraTakip.Data;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Settings;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Services.Reservations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using KiraTakip.Models.Dtos.Reservation;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class ReservationCompletionTests : IDisposable
{
    private static readonly DateTimeOffset UtcNow =
        new(2026, 8, 13, 7, 0, 0, TimeSpan.Zero);
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private int _chargeTypeId;

    public ReservationCompletionTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task Candidates_ShouldRespectGraceBoundaryStatusAndBatchSize()
    {
        var seed = await SeedAsync();
        var beforeBoundary = await AddReservationAsync(seed, ReservationStatus.Confirmed, new DateTime(2026, 8, 13, 9, 46, 0));
        var exactBoundary = await AddReservationAsync(seed, ReservationStatus.Confirmed, new DateTime(2026, 8, 13, 9, 45, 0));
        var afterGrace = await AddReservationAsync(seed, ReservationStatus.Confirmed, new DateTime(2026, 8, 13, 9, 44, 0));
        await AddReservationAsync(seed, ReservationStatus.PendingApproval, new DateTime(2026, 8, 13, 9, 0, 0));
        await AddReservationAsync(seed, ReservationStatus.Cancelled, new DateTime(2026, 8, 13, 9, 0, 0));
        await AddReservationAsync(seed, ReservationStatus.Rejected, new DateTime(2026, 8, 13, 9, 0, 0));
        var service = CreateService();

        var candidates = await service.FindCandidatesAsync(
            new FindReservationCompletionCandidatesInput(10));
        var firstCandidate = await service.FindCandidatesAsync(
            new FindReservationCompletionCandidatesInput(1));

        Assert.DoesNotContain(beforeBoundary.Id, candidates);
        Assert.Contains(exactBoundary.Id, candidates);
        Assert.Contains(afterGrace.Id, candidates);
        Assert.Equal([afterGrace.Id], firstCandidate);
    }

    [Fact]
    public async Task Completion_ShouldPersistTimestampAndBeIdempotent()
    {
        var seed = await SeedAsync();
        var reservation = await AddReservationAsync(
            seed,
            ReservationStatus.Confirmed,
            new DateTime(2026, 8, 13, 9, 45, 0));
        var service = CreateService();

        Assert.True(await service.CompleteAsync(new CompleteReservationInput(reservation.Id)));
        Assert.Equal(ReservationStatus.Completed, reservation.Status);
        Assert.Equal(new DateTime(2026, 8, 13, 10, 0, 0), reservation.CompletedAt);
        Assert.Equal("system", reservation.UpdatedBy);
        Assert.NotNull(reservation.UpdatedAt);
        Assert.False(await service.CompleteAsync(new CompleteReservationInput(reservation.Id)));
    }

    private ReservationCompletionService CreateService()
        => new(
            new ReservationRepository(_context),
            ReservationBusinessRulesTestFactory.Create(UtcNow),
            ReservationBusinessRulesTestFactory.CreatePolicyProvider(
                new ReservationPolicySettings { CompletionGraceMinutes = 15 }),
            new UnitOfWork(_context),
            new KiraTakip.Repositories.Spaces.SpaceLockRepository(_context));

    private async Task<(int UnitId, int TenantId)> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"TC-{suffix}", Name = $"Tamamlama Kiracısı {suffix}" };
        var chargeType = new ChargeType { Name = $"Tamamlama Borç Tipi {suffix}", Code = $"TCT_{suffix}", IsActive = true, Behavior = ChargeTypeBehavior.UserManual };
        _context.AddRange(tenant, chargeType);
        await _context.SaveChangesAsync();
        _chargeTypeId = chargeType.Id;
        var property = await SpaceTestSeed.AddRootAsync(_context, $"Tamamlama {suffix}");
        var unit = await SpaceTestSeed.AddChildAsync(_context, property, $"Salon {suffix}", 20m);
        unit.Usage = SpaceUsage.Reservable;
        await _context.SaveChangesAsync();
        return (unit.Id, tenant.Id);
    }

    private async Task<Reservation> AddReservationAsync(
        (int UnitId, int TenantId) seed,
        ReservationStatus status,
        DateTime endDate)
    {
        var reservation = new Reservation
        {
            ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
            SpaceId = seed.UnitId,
            ChargeTypeId = _chargeTypeId,
            TenantId = seed.TenantId,
            StartDate = endDate.AddHours(-1),
            EndDate = endDate,
            TotalDurationMinutes = 60,
            Status = status,
            Title = "Tamamlama testi"
        };
        _context.Add(reservation);
        await _context.SaveChangesAsync();
        return reservation;
    }
}

[Collection("Database collection")]
public class ReservationCompletionConcurrencyTests(DatabaseFixture fixture)
{
    private static readonly DateTimeOffset UtcNow =
        new(2026, 8, 13, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task MultipleInstances_ShouldCompleteReservationOnlyOnce()
    {
        int reservationId;
        int propertyId;
        int propertyTypeId;
        int unitTypeId;
        int unitId;
        int tenantId;
        int chargeTypeId;
        await using (var setup = fixture.CreateContext())
        {
            var suffix = Guid.NewGuid().ToString("N")[..8];
            var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"CT-{suffix}", Name = $"Çoklu Kiracı {suffix}" };
            var chargeType = new ChargeType { Name = $"Çoklu Borç Tipi {suffix}", Code = $"CCT_{suffix}", IsActive = true, Behavior = ChargeTypeBehavior.UserManual };
            setup.AddRange(tenant, chargeType);
            await setup.SaveChangesAsync();
            var property = await SpaceTestSeed.AddRootAsync(setup, $"Çoklu Tamamlama {suffix}");
            var unit = await SpaceTestSeed.AddChildAsync(setup, property, $"Salon {suffix}", 20m);
            unit.Usage = SpaceUsage.Reservable;
            await setup.SaveChangesAsync();
            var reservation = new Reservation
            {
                ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
                SpaceId = unit.Id,
                ChargeTypeId = chargeType.Id,
                TenantId = tenant.Id,
                StartDate = new DateTime(2026, 8, 13, 8, 0, 0),
                EndDate = new DateTime(2026, 8, 13, 9, 45, 0),
                TotalDurationMinutes = 105,
                Status = ReservationStatus.Confirmed,
                Title = "Çoklu instance testi"
            };
            setup.Add(reservation);
            await setup.SaveChangesAsync();
            reservationId = reservation.Id;
            propertyId = property.Id;
            propertyTypeId = property.SpaceTypeId;
            unitTypeId = unit.SpaceTypeId;
            unitId = unit.Id;
            tenantId = tenant.Id;
            chargeTypeId = chargeType.Id;
        }

        try
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = CompleteAsync(start.Task);
            var second = CompleteAsync(start.Task);
            start.SetResult();
            var results = await Task.WhenAll(first, second);

            Assert.Single(results, completed => completed);
            Assert.Single(results, completed => !completed);
        }
        finally
        {
            await using var cleanup = fixture.CreateContext();
            cleanup.Reservations.Remove(await cleanup.Reservations.SingleAsync(item => item.Id == reservationId));
            await cleanup.SaveChangesAsync();
            cleanup.Spaces.Remove(await cleanup.Spaces.SingleAsync(item => item.Id == unitId));
            await cleanup.SaveChangesAsync();
            var tenantCategoryIds = await TestTenantCategory.IdsOfAsync(cleanup, new[] { tenantId });
            cleanup.Tenants.Remove(await cleanup.Tenants.SingleAsync(item => item.Id == tenantId));
            cleanup.ChargeTypes.Remove(await cleanup.ChargeTypes.SingleAsync(item => item.Id == chargeTypeId));
            cleanup.Spaces.Remove(await cleanup.Spaces.SingleAsync(item => item.Id == propertyId));
            await cleanup.SaveChangesAsync();
            cleanup.SpaceTypes.RemoveRange(cleanup.SpaceTypes.Where(item => item.Id == unitTypeId || item.Id == propertyTypeId));
            await cleanup.SaveChangesAsync();
            await TestTenantCategory.DeleteAsync(cleanup, tenantCategoryIds);
        }

        async Task<bool> CompleteAsync(Task start)
        {
            await start;
            await using var context = fixture.CreateContext();
            await using var transaction = await context.Database.BeginTransactionAsync();
            var service = new ReservationCompletionService(
                new ReservationRepository(context),
                ReservationBusinessRulesTestFactory.Create(UtcNow),
                ReservationBusinessRulesTestFactory.CreatePolicyProvider(
                    new ReservationPolicySettings { CompletionGraceMinutes = 15 }),
                new UnitOfWork(context),
                new KiraTakip.Repositories.Spaces.SpaceLockRepository(context));
            var completed = await service.CompleteAsync(new CompleteReservationInput(reservationId));
            await transaction.CommitAsync();
            return completed;
        }
    }
}
