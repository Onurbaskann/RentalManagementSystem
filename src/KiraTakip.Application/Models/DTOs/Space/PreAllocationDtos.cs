using KiraTakip.Models.Common;
using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Space;

public enum PreAllocationDisplayStatus
{
    Active = 1,
    HoldElapsed = 2,
    Converted = 3,
    Removed = 4,
    Expired = 5,
    Cancelled = 6
}

public record CreatePreAllocationInput(
    int SpaceId,
    int TenantId,
    DateTime StartDate,
    DateTime EndDate,
    DateTime HoldUntil);

public record PreAllocationFilter(
    PreAllocationDisplayStatus? Status = null,
    int? TenantId = null,
    int? SpaceRootId = null);

public record PreAllocationHint(
    int Id, int TenantId, int SpaceId, string SpacePath, PreAllocationStatus Status, DateTime HoldUntil);

public class PreAllocationDto
{
    public int Id { get; set; }
    public int SpaceId { get; set; }
    public string SpaceCode { get; set; } = string.Empty;
    public string SpaceName { get; set; } = string.Empty;
    public int TenantId { get; set; }
    public string TenantName { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DateTime HoldUntil { get; set; }
    public PreAllocationStatus Status { get; set; }
    public PreAllocationDisplayStatus DisplayStatus { get; set; }
    public int? LeaseId { get; set; }
    public string? StatusReason { get; set; }
    public DateTime? StatusChangedAt { get; set; }
    public string? StatusChangedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

public record FindPreAllocationExpirationCandidatesInput(int BatchSize);

public record ExpirePreAllocationInput(int PreAllocationId);

public record GetPreAllocationsPageInput(TableQuery Query, PreAllocationFilter Filter);

public record GetPreAllocationByIdInput(int Id);

public record ExtendPreAllocationInput(int Id, DateTime NewHoldUntil);

public record CancelPreAllocationInput(int Id, string? Reason);
