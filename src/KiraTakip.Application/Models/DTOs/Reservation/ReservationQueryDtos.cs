using KiraTakip.Models.Common;

namespace KiraTakip.Models.Dtos.Reservation;

public record GetSpaceReservationsPageInput(int SpaceId, TableQuery Query);

public record GetSpaceReservationCountInput(int SpaceId);

public record GetTenantReservationsPageInput(
    TableQuery Query);
