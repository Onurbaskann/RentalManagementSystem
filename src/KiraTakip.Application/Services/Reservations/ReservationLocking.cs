using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos.Reservation;
using KiraTakip.Repositories.Interfaces.Reservations;
using KiraTakip.Repositories.Interfaces.Spaces;

namespace KiraTakip.Services.Reservations;

internal static class ReservationLocking
{
    // Spec §6.1 sırası: kök Shared (Id artan) → Reservation.Space Exclusive (Id artan).
    public static async Task AcquireSpaceLocksAsync(
        IReservationRepository reservationRepository,
        ISpaceLockRepository lockRepository,
        params ReservationSpaceContextDto?[] spaces)
    {
        var known = spaces.OfType<ReservationSpaceContextDto>().ToList();
        await lockRepository.AcquireRootLockAsync(
            known.Select(space => SpaceTreePolicy.GetRootId(space.Path)),
            SpaceLockMode.Shared);

        foreach (var spaceId in known.Select(space => space.SpaceId).Distinct().Order())
            await reservationRepository.AcquireSpaceDecisionLockAsync(spaceId);
    }
}
