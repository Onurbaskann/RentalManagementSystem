using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos;

public class ReservationListItemDto
{
    public int Id { get; set; }
    public string ReservationNo { get; set; } = string.Empty;
    public int SpaceId { get; set; }
    public string SpaceName { get; set; } = string.Empty;
    public string SpacePath { get; set; } = string.Empty;
    public string SpaceNamePath { get; set; } = string.Empty;
    public int TenantId { get; set; }
    public string TenantDisplayName { get; set; } = string.Empty;
    public int? ChargeId { get; set; }
    public string? ChargeNo { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int TotalDurationMinutes { get; set; }
    public int FreeDurationMinutes { get; set; }
    public int PaidDurationMinutes { get; set; }
    public decimal TotalAmount { get; set; }
    public ReservationStatus Status { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Notes { get; set; }
    public string? InternalNotes { get; set; }
    public string? CancellationReason { get; set; }
    public string? RejectionReason { get; set; }
    public string? RequestedByDisplayName { get; set; }
    public string? RequestedByEmailAddress { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime? RejectedAt { get; set; }
    public string? RejectedByDisplayName { get; set; }
    public List<ReservationAttendeeDto> Attendees { get; set; } = [];
    public byte[] RowVersion { get; set; } = [];
}

public record ReservationAttendeeDto(
    string DisplayName,
    string EmailAddress,
    bool IsReservationOwner);
