using KiraTakip.Models.Common;

namespace KiraTakip.Models.Dtos.Reservation;

public record GetTenantReservationsInput(
    int TenantId);

public record GetTenantReservationsPageInput(
    int TenantId,
    TableQuery Query);
