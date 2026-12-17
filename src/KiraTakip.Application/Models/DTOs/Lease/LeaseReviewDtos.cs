using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Lease;

public sealed record GetLeaseReviewHistoryInput(int LeaseId);

public sealed record GetLeaseApprovalPreviewInput(int LeaseId);

public sealed record LeaseReviewHistoryDto(
    int Id,
    LeaseReviewActionType ActionType,
    LeaseStatus? FromStatus,
    LeaseStatus? ToStatus,
    string? Explanation,
    string ActorDisplayName,
    DateTime ActionDate);

public sealed record LeaseDraftAreaDto(
    int SpaceId,
    string NamePath,
    string TypeName,
    SpaceUsage Usage,
    decimal Area,
    decimal RentedArea);

public sealed class LeaseDraftEditDto
{
    public int LeaseId { get; init; }
    public string LeaseNo { get; init; } = string.Empty;
    public int TenantId { get; init; }
    public IReadOnlyList<LeaseDraftAreaDto> Areas { get; init; } = [];
    public DateTime StartDate { get; init; }
    public DateTime EndDate { get; init; }
    public DueDateRuleType DueDateRuleType { get; init; }
    public int DueDay { get; init; }
    public string? Description { get; init; }
    public bool IsRentFree { get; init; }
    public BillingPeriod BillingPeriod { get; init; } = BillingPeriod.Monthly;
    public bool IsTufeIncreaseEnabled { get; init; }
    public decimal? PerformanceBondAmount { get; init; }
    public LeaseStatus Status { get; init; }
    public byte[] RowVersion { get; init; } = [];
    public string OwnerUserId { get; init; } = string.Empty;
    public string OwnerDisplayName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public IReadOnlyList<LeaseRateDto> RateOverrides { get; init; } = [];
    public LeaseReviewHistoryDto? LatestRevision { get; set; }
}

public sealed record GetTenantPortalLeasesPageInput(
    int TenantId,
    KiraTakip.Models.Common.TableQuery Query);

public sealed record GetLeaseDraftInput(int LeaseId);

/// <summary>Taslak oluşturma sırasında sözleşmeye eklenen belge (taslakla aynı işlemde yazılır).</summary>
public sealed record LeaseDraftDocumentUploadInput(
    int DocumentTypeId,
    string FileName,
    string MimeType,
    byte[] Content);

/// <summary>Tekli başvuruda bir alan için faturalanan m² (LeaseArea.RentedArea).</summary>
public sealed record LeaseSpaceAreaInput(int SpaceId, decimal BilledArea);

public sealed record CreateLeaseDraftInput(
    IReadOnlyList<int> SpaceIds,
    int TenantId,
    DateTime StartDate,
    DateTime EndDate,
    DueDateRuleType DueDateRuleType,
    int DueDay,
    string? Description,
    IReadOnlyCollection<LeaseRateOverrideInput> RateOverrides,
    bool IsRentFree = false,
    IReadOnlyList<int>? ShownPreAllocationIds = null,
    bool ConfirmPreAllocationRemoval = false,
    IReadOnlyList<LeaseDraftDocumentUploadInput>? Documents = null,
    IReadOnlyList<LeaseSpaceAreaInput>? BilledAreas = null,
    BillingPeriod BillingPeriod = BillingPeriod.Monthly,
    bool IsTufeIncreaseEnabled = false,
    decimal? PerformanceBondAmount = null);

public sealed record UpdateLeasePerformanceBondInput(int LeaseId, decimal? PerformanceBondAmount);

public sealed record UpdateLeaseDraftInput(
    int LeaseId,
    IReadOnlyList<int> SpaceIds,
    int TenantId,
    DateTime StartDate,
    DateTime EndDate,
    DueDateRuleType DueDateRuleType,
    int DueDay,
    string? Description,
    IReadOnlyCollection<LeaseRateOverrideInput> RateOverrides,
    byte[] ExpectedRowVersion,
    bool IsRentFree = false,
    IReadOnlyList<int>? ShownPreAllocationIds = null,
    bool ConfirmPreAllocationRemoval = false,
    IReadOnlyList<LeaseSpaceAreaInput>? BilledAreas = null,
    BillingPeriod BillingPeriod = BillingPeriod.Monthly,
    bool IsTufeIncreaseEnabled = false,
    decimal? PerformanceBondAmount = null);

public sealed record ResubmitLeaseRevisionInput(
    int LeaseId,
    IReadOnlyList<int> SpaceIds,
    int TenantId,
    DateTime StartDate,
    DateTime EndDate,
    DueDateRuleType DueDateRuleType,
    int DueDay,
    string? Description,
    IReadOnlyCollection<LeaseRateOverrideInput> RateOverrides,
    string? Explanation,
    byte[] ExpectedRowVersion,
    bool IsRentFree = false,
    IReadOnlyList<int>? ShownPreAllocationIds = null,
    bool ConfirmPreAllocationRemoval = false,
    IReadOnlyList<LeaseSpaceAreaInput>? BilledAreas = null,
    BillingPeriod BillingPeriod = BillingPeriod.Monthly,
    bool IsTufeIncreaseEnabled = false,
    decimal? PerformanceBondAmount = null);

public sealed record RequestLeaseRevisionInput(
    int LeaseId,
    string Explanation,
    byte[] ExpectedRowVersion);

public sealed record ApproveLeaseInput(
    int LeaseId,
    string? Explanation,
    byte[] ExpectedRowVersion,
    IReadOnlyList<LeaseRateFreezeDecision>? RateDecisions = null);

public sealed record DeleteLeaseDraftInput(
    int LeaseId,
    string Explanation,
    byte[] ExpectedRowVersion);
