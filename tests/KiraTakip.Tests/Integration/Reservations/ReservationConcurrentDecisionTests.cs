using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Services;
using KiraTakip.Services.Reservations;
using Microsoft.EntityFrameworkCore;
using KiraTakip.Models.Dtos.Reservation;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class ReservationConcurrentDecisionTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task ConflictingPendingRequests_ShouldNotBothBeApprovedConcurrently()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        // Seed try içinde — seed sırasında bir hata olursa o ana kadar commit edilmiş kayıtlar yine
        // de finally'de temizlenir (bkz. PaymentConcurrentLineItemTests'teki aynı düzeltme).
        int propertyId = 0;
        string propertyPath = string.Empty;
        int propertyTypeId = 0;
        int unitTypeId = 0;
        int unitId = 0;
        int tenantId = 0;
        int chargeTypeId = 0;
        int firstReservationId = 0;
        int secondReservationId = 0;
        string actorId = string.Empty;
        byte[] firstVersion = [];
        byte[] secondVersion = [];

        try
        {
        await using (var setup = fixture.CreateContext())
        {
            var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"PK-{suffix}", Name = $"Paralel Kiracı {suffix}" };
            var chargeType = new ChargeType { Name = $"Paralel Borç Tipi {suffix}", Code = $"PCT_{suffix}", IsActive = true, Behavior = ChargeTypeBehavior.UserManual };
            setup.AddRange(tenant, chargeType);
            await setup.SaveChangesAsync();
            tenantId = tenant.Id;
            chargeTypeId = chargeType.Id;
            var property = await SpaceTestSeed.AddRootAsync(setup, $"Paralel Karar {suffix}");
            propertyId = property.Id;
            propertyPath = property.Path;
            propertyTypeId = property.SpaceTypeId;
            var unit = await SpaceTestSeed.AddChildAsync(setup, property, $"Toplantı Salonu {suffix}", 20m);
            unit.Usage = SpaceUsage.Reservable;
            unitTypeId = unit.SpaceTypeId;
            unitId = unit.Id;
            await setup.SaveChangesAsync();
            var first = CreatePending(unit.Id, tenant.Id, chargeType.Id);
            var second = CreatePending(unit.Id, tenant.Id, chargeType.Id);
            setup.AddRange(first, second);
            await setup.SaveChangesAsync();

            firstReservationId = first.Id;
            secondReservationId = second.Id;
            firstVersion = first.RowVersion.ToArray();
            secondVersion = second.RowVersion.ToArray();
            actorId = await setup.Users.Select(user => user.Id).FirstAsync();
        }

            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstTask = ApproveAsync(firstReservationId, firstVersion, ready.Task);
            var secondTask = ApproveAsync(secondReservationId, secondVersion, ready.Task);
            ready.SetResult();
            var results = await Task.WhenAll(firstTask, secondTask);

            Assert.Single(results, result => result == "approved");
            Assert.Single(results, result => result == "RESERVATION_APPROVAL_TIME_CONFLICT");

            await using var verify = fixture.CreateContext();
            Assert.Equal(1, await verify.Reservations.CountAsync(reservation =>
                (reservation.Id == firstReservationId || reservation.Id == secondReservationId)
                && reservation.Status == ReservationStatus.Confirmed));
        }
        finally
        {
            // Where(...) + RemoveRange — SingleAsync değil: seed yarım kalmışsa NotFound patlamasın.
            await using var cleanup = fixture.CreateContext();
            cleanup.Reservations.RemoveRange(cleanup.Reservations.Where(reservation =>
                reservation.Id == firstReservationId || reservation.Id == secondReservationId));
            await cleanup.SaveChangesAsync();
            cleanup.Spaces.RemoveRange(cleanup.Spaces.Where(space => space.Id == unitId));
            await cleanup.SaveChangesAsync();
            var tenantCategoryIds = await TestTenantCategory.IdsOfAsync(cleanup, new[] { tenantId });
            cleanup.Tenants.RemoveRange(cleanup.Tenants.Where(tenant => tenant.Id == tenantId));
            cleanup.ChargeTypes.RemoveRange(cleanup.ChargeTypes.Where(type => type.Id == chargeTypeId));
            cleanup.Spaces.RemoveRange(cleanup.Spaces.Where(space => space.Id == propertyId));
            await cleanup.SaveChangesAsync();
            cleanup.SpaceTypes.RemoveRange(cleanup.SpaceTypes.Where(spaceType => spaceType.Id == unitTypeId || spaceType.Id == propertyTypeId));
            await cleanup.SaveChangesAsync();
            await TestTenantCategory.DeleteAsync(cleanup, tenantCategoryIds);
        }

        async Task<string> ApproveAsync(int reservationId, byte[] rowVersion, Task start)
        {
            await start;
            await using var context = fixture.CreateContext();
            await using var transaction = await context.Database.BeginTransactionAsync();
            var scopeReader = TestScopes.For(propertyPath);
            var service = new ReservationService(
                new ReservationRepository(context),
                null!, null!, null!, null!,
                ReservationBusinessRulesTestFactory.Create(scopeReader: scopeReader),
                scopeReader,
                new ReservationTestUserContext(actorId),
                new TestCurrentUserPermissions(),
                new UnitOfWork(context),
                new KiraTakip.Infrastructure.Persistence.EfCoreConcurrencyViolationDetector(),
                new KiraTakip.Repositories.Spaces.SpaceLockRepository(context));
            try
            {
                await service.ApproveAsync(new ApproveReservationInput(
                    reservationId,
                    rowVersion));
                await transaction.CommitAsync();
                return "approved";
            }
            catch (BusinessException exception)
            {
                await transaction.RollbackAsync();
                return exception.Code ?? "business-error";
            }
        }
    }

    private static Reservation CreatePending(int unitId, int tenantId, int chargeTypeId)
        => new()
        {
            ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
            SpaceId = unitId,
            ChargeTypeId = chargeTypeId,
            TenantId = tenantId,
            StartDate = new DateTime(2026, 10, 1, 9, 0, 0),
            EndDate = new DateTime(2026, 10, 1, 10, 0, 0),
            TotalDurationMinutes = 60,
            Status = ReservationStatus.PendingApproval,
            Title = "Paralel karar testi"
        };
}
