using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Reservation;

public record GetReservationByIdInput(
    int ReservationId);

public record GetTenantReservationByIdInput(
    int ReservationId);

public record CalculateReservationInput(
    int SpaceId,
    DateTime StartDate,
    DateTime EndDate);

public record CreateReservationRequestInput(
    int SpaceId,
    int TenantId,
    DateTime StartDate,
    DateTime EndDate,
    string Title,
    string? Description,
    string? Notes,
    string? InternalNotes,
    IReadOnlyList<ReservationAttendeePolicyInput> Attendees,
    bool CreateAndApprove);

public record CancelReservationInput(
    int ReservationId,
    string Reason);

public record CancelTenantReservationInput(
    int ReservationId,
    string Reason);

public record ApproveReservationInput(
    int ReservationId,
    byte[] ExpectedRowVersion);

public record RejectReservationInput(
    int ReservationId,
    string Reason,
    byte[] ExpectedRowVersion);

public record UpdateReservationInput(
    int ReservationId,
    int SpaceId,
    int TenantId,
    DateTime StartDate,
    DateTime EndDate,
    string Title,
    string? Description,
    string? Notes,
    string? InternalNotes,
    IReadOnlyList<ReservationAttendeePolicyInput> Attendees,
    byte[] ExpectedRowVersion,
    string? OverrideReason);

public record TransferReservationToChargeInput(
    int ReservationId);

public record ReservationAttendeePolicyInput(
    string? DisplayName,
    string? EmailAddress,
    bool IsReservationOwner);

public record ReservationContentPolicyInput(
    string? Title,
    string? Description,
    string? Notes,
    string? InternalNotes,
    IReadOnlyList<ReservationAttendeePolicyInput> Attendees);

public record ReservationSpaceContextDto(
    int SpaceId,
    string Path,
    bool IsSpaceActive,
    SpaceUsage Usage);

public record ReservationSpaceOptionDto(int Id, string Name, string Path, string NamePath);

public record ReservationTenantOptionDto(int Id, string DisplayName);

public record ReservationFormOptionsDto(
    List<ReservationSpaceOptionDto> Spaces,
    List<ReservationTenantOptionDto> Tenants);

public class ReservationCalculationResultDto
{
    public int TotalDurationMinutes { get; set; }
    public int FreeDurationMinutes { get; set; }
    public int PaidDurationMinutes { get; set; }
    public int PaidPeriodCount { get; set; }
    public decimal UnitRate { get; set; }
    public decimal RateAmount { get; set; }
    public decimal VatRate { get; set; }
    public decimal VatAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public int? ChargeTypeId { get; set; }
    public bool HasRateRule { get; set; }
    public string? ErrorMessage { get; set; }
}
