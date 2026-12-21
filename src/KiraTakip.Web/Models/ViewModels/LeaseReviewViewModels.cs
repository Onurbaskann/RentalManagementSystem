using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Dtos.Lease;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace KiraTakip.Web.Models.ViewModels;

public interface ILeaseFormViewModel
{
    List<int> SpaceIds { get; set; }
    int TenantId { get; set; }
    DateTime StartDate { get; set; }
    DateTime EndDate { get; set; }
    DueDateRuleType DueDateRuleType { get; set; }
    int DueDay { get; set; }
    string? Description { get; set; }
    bool IsRentFree { get; set; }
    BillingPeriod BillingPeriod { get; set; }
    bool IsTufeIncreaseEnabled { get; set; }
    decimal? PerformanceBondAmount { get; set; }
    List<int> ShownPreAllocationIds { get; set; }
    bool ConfirmPreAllocationRemoval { get; set; }
    List<LeaseSpaceOptionDto> SelectedSpaces { get; set; }
    List<LeaseSpaceRootDto> SpaceTreeRoots { get; set; }
    List<TenantListItemDto> Tenants { get; set; }
    List<LeaseLineItemInputDto> LeaseLineItems { get; set; }
    List<LeaseBilledAreaFormItem> BilledAreas { get; set; }
    List<LeaseBilledAreaFormItem> SavedBilledAreas { get; }
    bool CanEditBilledArea { get; set; }
}

public static class LeaseBilledAreaFormState
{
    public static IReadOnlyDictionary<int, decimal> ToDictionary(IEnumerable<LeaseBilledAreaFormItem> items)
        => items.GroupBy(item => item.SpaceId).ToDictionary(group => group.Key, group => group.First().BilledArea);
}

public sealed class LeaseBilledAreaFormItem
{
    public int SpaceId { get; set; }
    public decimal BilledArea { get; set; }
}

public sealed class LeaseDraftViewModel : ILeaseFormViewModel
{
    public List<LeaseBilledAreaFormItem> BilledAreas { get; set; } = [];
    [BindNever]
    public List<LeaseBilledAreaFormItem> SavedBilledAreas { get; set; } = [];
    public bool CanEditBilledArea { get; set; }
    public int LeaseId { get; set; }
    public string LeaseNo { get; set; } = string.Empty;
    public List<int> SpaceIds { get; set; } = [];
    public int TenantId { get; set; }
    public IReadOnlyList<LeaseDraftAreaDto> Areas { get; set; } = [];
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DueDateRuleType DueDateRuleType { get; set; }
    public int DueDay { get; set; }
    public string? Description { get; set; }
    public bool IsRentFree { get; set; }
    public BillingPeriod BillingPeriod { get; set; } = BillingPeriod.Monthly;
    public bool IsTufeIncreaseEnabled { get; set; }
    public decimal? PerformanceBondAmount { get; set; }
    public List<int> ShownPreAllocationIds { get; set; } = [];
    public bool ConfirmPreAllocationRemoval { get; set; }
    public LeaseStatus Status { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public string OwnerDisplayName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public bool CanEdit { get; set; }
    public bool CanUploadDocument { get; set; }
    public bool CanApprove { get; set; }
    public LeaseApprovalPreviewViewModel? ApprovalPreview { get; set; }
    public bool CanRequestRevision { get; set; }
    public bool CanDelete { get; set; }
    public int? GroupId { get; set; }
    public int GroupMemberCount { get; set; }
    public bool IsGrouped => GroupId.HasValue;
    public List<LeaseSpaceOptionDto> SelectedSpaces { get; set; } = [];
    public List<LeaseSpaceRootDto> SpaceTreeRoots { get; set; } = [];
    public List<TenantListItemDto> Tenants { get; set; } = [];
    public List<LeaseLineItemInputDto> LeaseLineItems { get; set; } = [];
    public IReadOnlyList<LeaseReviewHistoryDto> ReviewHistory { get; set; } = [];
    public LeaseReviewHistoryDto? LatestRevision { get; set; }
    public List<LeaseDraftDocumentViewModel> Documents { get; set; } = [];
    public List<LeaseDraftDocumentTypeViewModel> DocumentTypes { get; set; } = [];

    public void ApplyPostedFields(LeaseDraftViewModel posted)
    {
        SpaceIds = posted.SpaceIds;
        if (posted.BilledAreas.Count > 0) BilledAreas = posted.BilledAreas;
        TenantId = posted.TenantId;
        StartDate = posted.StartDate;
        EndDate = posted.EndDate;
        DueDateRuleType = posted.DueDateRuleType;
        DueDay = posted.DueDay;
        Description = posted.Description;
        IsRentFree = posted.IsRentFree;
        BillingPeriod = posted.BillingPeriod;
        IsTufeIncreaseEnabled = posted.IsTufeIncreaseEnabled;
        PerformanceBondAmount = posted.PerformanceBondAmount;
        LeaseLineItems = posted.LeaseLineItems;
        ShownPreAllocationIds = posted.ShownPreAllocationIds;
        ConfirmPreAllocationRemoval = posted.ConfirmPreAllocationRemoval;
    }
}

public sealed record LeaseDraftDocumentViewModel(
    int Id,
    int DocumentTypeId,
    string DocumentTypeName,
    string FileName,
    long FileSize,
    string? Description);

public sealed record LeaseDraftDocumentTypeViewModel(
    int Id,
    string Name,
    string? Description,
    bool Required,
    string AllowedExtensions,
    int MaxSizeMb);

public sealed class RequestLeaseRevisionViewModel
{
    public int LeaseId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public byte[] RowVersion { get; set; } = [];
}

public sealed class DeleteLeaseDraftViewModel
{
    public int LeaseId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ApproveLeaseViewModel
{
    public int LeaseId { get; set; }
    public string? Explanation { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public List<LeaseRateDecisionFormModel> RateDecisions { get; set; } = [];
}

public sealed class UploadLeaseDraftDocumentViewModel
{
    public int LeaseId { get; set; }
    public int DocumentTypeId { get; set; }
    public IFormFile? File { get; set; }
    public int? ReplaceDocumentId { get; set; }
}
