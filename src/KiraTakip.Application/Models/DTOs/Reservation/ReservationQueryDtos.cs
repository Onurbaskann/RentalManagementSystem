using KiraTakip.Models.Common;

namespace KiraTakip.Models.Dtos.Reservation;

public record GetTenantReservationsInput(
    int TenantId);

public record GetSpaceReservationsPageInput(int SpaceId, TableQuery Query);

public record GetSpaceReservationCountInput(int SpaceId);

public record GetTenantReservationsPageInput(
    int TenantId,
    TableQuery Query);
