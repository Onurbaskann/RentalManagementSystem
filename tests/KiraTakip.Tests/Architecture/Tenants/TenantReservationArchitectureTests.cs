using KiraTakip.Authorization;
using KiraTakip.Web.Authorization;
using KiraTakip.Web.Controllers;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Reservations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using KiraTakip.Models.Dtos.Reservation;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class TenantReservationArchitectureTests : IDisposable
{
    private static readonly DateTime CurrentTime = new(2026, 7, 27, 12, 0, 0);
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public TenantReservationArchitectureTests(DatabaseFixture fixture)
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
    public void Controller_ShouldRequireTenantId()
    {
        var attributes = typeof(TenantReservationController)
            .GetCustomAttributes(typeof(RequireKiraciIdAttribute), inherit: true);

        Assert.Single(attributes);
    }

    [Fact]
    public async Task TenantList_ShouldApplyExplicitTenantScope()
    {
        var seed = await SeedAsync();
        var repository = new ReservationRepository(_context);

        var reservations = await repository.GetTenantListAsync(
            seed.FirstTenantId,
            new SpaceAccessScope(true, []));

        var reservation = Assert.Single(reservations);
        Assert.Equal(seed.FirstTenantId, reservation.TenantId);
        Assert.Equal(seed.FirstReservationId, reservation.Id);
    }

    [Fact]
    public async Task TenantList_ShouldNotDeriveCompletedStatusFromCurrentTime()
    {
        var seed = await SeedAsync();
        var repository = new ReservationRepository(_context);

        var reservations = await repository.GetTenantListAsync(
            seed.FirstTenantId,
            new SpaceAccessScope(true, []));

        Assert.Equal(ReservationStatus.Confirmed, Assert.Single(reservations).Status);

        var storedStatus = await _context.Reservations
            .AsNoTracking()
            .Where(reservation => reservation.Id == seed.FirstReservationId)
            .Select(reservation => reservation.Status)
            .SingleAsync();
        Assert.Equal(ReservationStatus.Confirmed, storedStatus);
    }

    [Fact]
    public async Task Service_ShouldGuardMissingTenant()
    {
        var service = new ReservationService(
            new ReservationRepository(_context),
            null!,
            null!,
            null!,
            new TenantRepository(_context, TestBusinessClock.Create()),
            new ReservationBusinessRules(
                ReservationBusinessRulesTestFactory.CreatePolicyProvider(),
                TestScopes.Global(),
                TestBusinessClock.Create()),
            TestScopes.Global(),
            new ReservationTestUserContext("tenant-user", tenantId: int.MaxValue),
            null!,
            null!,
            new KiraTakip.Infrastructure.Persistence.EfCoreConcurrencyViolationDetector(),
            null!);

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            service.GetTenantReservationsAsync());

        Assert.Equal("TENANT_RESERVATION_TENANT_NOT_FOUND", exception.Code);
        Assert.Equal(ErrorType.NotFound, exception.ErrorType);
    }

    [Fact]
    public async Task TenantList_ShouldHonorEmptySpaceScope()
    {
        var seed = await SeedAsync();
        var directSpaceReservations = await new ReservationRepository(_context).GetTenantListAsync(
            seed.FirstTenantId,
            new SpaceAccessScope(false, [seed.FirstSpacePath]));
        Assert.Single(directSpaceReservations);

        var reservations = await new ReservationRepository(_context).GetTenantListAsync(
            seed.FirstTenantId,
            new SpaceAccessScope(false, []));

        Assert.Empty(reservations);
    }
    private async Task<TenantReservationSeed> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var firstTenant = new Tenant
        {
            TenantCategory = TestTenantCategory.New(),
            TenantNo = $"TR1-{suffix}",
            Name = $"Birinci Rezervasyon Kiracısı {suffix}"
        };
        var secondTenant = new Tenant
        {
            TenantCategory = TestTenantCategory.New(),
            TenantNo = $"TR2-{suffix}",
            Name = $"İkinci Rezervasyon Kiracısı {suffix}"
        };
        var chargeType = new ChargeType
        {
            Name = $"Rezervasyon Borç Tipi {suffix}",
            Code = $"TR_{suffix}",
            Behavior = ChargeTypeBehavior.ReservationSpecific
        };

        _context.AddRange(firstTenant, secondTenant, chargeType);
        await _context.SaveChangesAsync();

        var root = await SpaceTestSeed.AddRootAsync(_context, $"Rezervasyon Kök {suffix}");
        var firstUnit = await SpaceTestSeed.AddChildAsync(_context, root, $"Birinci Alan {suffix}", 10);
        var secondUnit = await SpaceTestSeed.AddChildAsync(_context, root, $"İkinci Alan {suffix}", 10);
        firstUnit.Usage = SpaceUsage.Reservable;
        secondUnit.Usage = SpaceUsage.Reservable;
        await _context.SaveChangesAsync();

        var firstReservation = CreateReservation(
            firstUnit.Id,
            chargeType.Id,
            firstTenant.Id,
            CurrentTime.AddHours(-2),
            CurrentTime.AddHours(-1));
        var secondReservation = CreateReservation(
            secondUnit.Id,
            chargeType.Id,
            secondTenant.Id,
            CurrentTime.AddHours(1),
            CurrentTime.AddHours(2));
        _context.AddRange(firstReservation, secondReservation);
        await _context.SaveChangesAsync();

        return new TenantReservationSeed(
            firstTenant.Id,
            firstReservation.Id,
            firstUnit.Path);
    }

    private static Reservation CreateReservation(
        int spaceId,
        int chargeTypeId,
        int tenantId,
        DateTime startDate,
        DateTime endDate)
        => new()
        {
            ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
            SpaceId = spaceId,
            ChargeTypeId = chargeTypeId,
            TenantId = tenantId,
            StartDate = startDate,
            EndDate = endDate,
            TotalDurationMinutes = 60,
            PaidDurationMinutes = 60,
            UnitRate = 100,
            RateAmount = 100,
            TotalAmount = 100,
            Status = ReservationStatus.Confirmed
        };

    private sealed record TenantReservationSeed(
        int FirstTenantId,
        int FirstReservationId,
        string FirstSpacePath);
}
