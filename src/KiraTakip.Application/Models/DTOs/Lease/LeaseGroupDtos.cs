using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Lease;

public sealed record GetLeaseGroupApprovalPreviewInput(int GroupId);

public sealed record GetLeaseGroupExtensionPreviewInput(int GroupId, DateTime NewEndDate);

public sealed record GetLeaseGroupLinkByLeaseIdInput(int LeaseId);

/// <summary>
/// Gruptaki bir sözleşme satırı. UpdateGroup'ta LeaseId dolu satır mevcut sözleşmeyi günceller,
/// null satır yeni sözleşme ekler; listede olmayan mevcut sözleşme gruptan çıkarılır (silinir).
/// </summary>
public sealed record LeaseGroupMemberInput(
    int? LeaseId,
    int TenantId,
    decimal Area,
    IReadOnlyCollection<LeaseRateOverrideInput> RateOverrides);

public sealed record CreateLeaseGroupInput(
    int SpaceId,
    DateTime StartDate,
    DateTime EndDate,
    DueDateRuleType DueDateRuleType,
    int DueDay,
    string? Description,
    bool IsRentFree,
    IReadOnlyCollection<LeaseGroupMemberInput> Members,
    string ActorUserId,
    IReadOnlyList<int>? ShownPreAllocationIds = null,
    bool ConfirmPreAllocationRemoval = false);

public sealed record UpdateLeaseGroupInput(
    int GroupId,
    byte[] ExpectedRowVersion,
    DateTime StartDate,
    DateTime EndDate,
    DueDateRuleType DueDateRuleType,
    int DueDay,
    string? Description,
    bool IsRentFree,
    IReadOnlyCollection<LeaseGroupMemberInput> Members,
    string ActorUserId,
    IReadOnlyList<int>? ShownPreAllocationIds = null,
    bool ConfirmPreAllocationRemoval = false);

public sealed record ResubmitLeaseGroupInput(
    int GroupId,
    byte[] ExpectedRowVersion,
    string? Explanation,
    string ActorUserId,
    IReadOnlyList<int>? ShownPreAllocationIds = null,
    bool ConfirmPreAllocationRemoval = false);

public sealed record DeleteLeaseGroupDraftInput(
    int GroupId,
    byte[] ExpectedRowVersion,
    string Explanation,
    string ActorUserId);

/// <summary>RateDecisions: üye sözleşme Id'si → eksik tarife kararları.</summary>
public sealed record ApproveLeaseGroupInput(
    int GroupId,
    byte[] ExpectedRowVersion,
    string? Explanation,
    string ActorUserId,
    IReadOnlyDictionary<int, IReadOnlyList<LeaseRateFreezeDecision>>? RateDecisions = null);

/// <summary>Uzatmada sözleşme başına tarife satırları (A2). Listelenmeyen sözleşme için boş kabul edilir.</summary>
public sealed record ExtendLeaseGroupMemberInput(
    int LeaseId,
    IReadOnlyCollection<LeaseRateOverrideInput> RateOverrides);

public sealed record ExtendLeaseGroupInput(
    int GroupId,
    byte[] ExpectedRowVersion,
    DateTime NewEndDate,
    bool IsVatApplied,
    decimal VatRate,
    decimal? InflationRate,
    string? Description,
    bool CanOverrideRate,
    IReadOnlyCollection<ExtendLeaseGroupMemberInput> Members,
    string ActorUserId,
    IReadOnlyDictionary<int, IReadOnlyList<LeaseRateFreezeDecision>>? RateDecisions = null);
public sealed record TerminateLeaseGroupInput(
    int GroupId,
    byte[] ExpectedRowVersion,
    DateTime TerminationDate,
    string TerminationReason,
    string? Description,
    string ActorUserId);

/// <summary>Eski grup feshedilir, yeni grup (PreviousGroupId = GroupId) Draft açılır. Members satırlarında LeaseId null olmalıdır.</summary>
public sealed record RestructureLeaseGroupInput(
    int GroupId,
    byte[] ExpectedRowVersion,
    DateTime TerminationDate,
    string TerminationReason,
    string? TerminationDescription,
    DateTime StartDate,
    DateTime EndDate,
    DueDateRuleType DueDateRuleType,
    int DueDay,
    string? Description,
    bool IsRentFree,
    IReadOnlyCollection<LeaseGroupMemberInput> Members,
    string ActorUserId,
    IReadOnlyList<int>? ShownPreAllocationIds = null,
    bool ConfirmPreAllocationRemoval = false);

public sealed record RestructureLeaseGroupResult(LeaseGroup NewGroup, IReadOnlyList<RetainedChargeDto> Retained);

public sealed record GetLeaseGroupInput(int GroupId);

public sealed class LeaseGroupMemberDto
{
    public int LeaseId { get; init; }
    public string LeaseNo { get; init; } = string.Empty;
    public int TenantId { get; init; }
    public string TenantName { get; init; } = string.Empty;
    public LeaseStatus Status { get; init; }
    public decimal Area { get; init; }
    public byte[] RowVersion { get; init; } = [];
    public IReadOnlyList<LeaseRateDto> RateOverrides { get; init; } = [];
    public LeaseReviewHistoryDto? LatestRevision { get; set; }
}

/// <summary>Grup detayı; aynı zamanda grup düzenleme formunu doldurmak için kullanılır.</summary>
public sealed class LeaseGroupDetailDto
{
    public int GroupId { get; init; }
    public byte[] RowVersion { get; init; } = [];
    public int? PreviousGroupId { get; init; }
    public int SpaceId { get; init; }
    public string SpaceName { get; init; } = string.Empty;
    public string SpacePath { get; init; } = string.Empty;
    public decimal SpaceArea { get; init; }
    public DateTime StartDate { get; init; }
    public DateTime EndDate { get; init; }
    public DueDateRuleType DueDateRuleType { get; init; }
    public int DueDay { get; init; }
    public string? Description { get; init; }
    public bool IsRentFree { get; init; }
    public string OwnerUserId { get; init; } = string.Empty;
    public string OwnerDisplayName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public IReadOnlyList<LeaseGroupMemberDto> Members { get; init; } = [];
}

/// <summary>Sözleşmenin grup bilgisi (Lease/Draft ekranında gruba bağlantı için).</summary>
public sealed record LeaseGroupLinkDto(int GroupId, int MemberCount);
