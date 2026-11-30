namespace KiraTakip.Models.Dtos.Reservation;

public record SaveReservationRateRuleInput(
    int Id,
    int SpaceId,
    int ChargeTypeId,
    int FreeDurationMinutes,
    int BillingPeriodMinutes,
    decimal PeriodRate,
    decimal KdvRate,
    string? Description,
    bool IsActive);

public record GetRateRuleByIdInput(int Id);

public record ToggleRateRuleStatusInput(int Id);

