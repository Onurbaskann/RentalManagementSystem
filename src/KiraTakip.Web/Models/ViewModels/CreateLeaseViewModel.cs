using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace KiraTakip.Web.Models.ViewModels;

public class CreateLeaseViewModel : ILeaseFormViewModel
{
    public List<int> SpaceIds { get; set; } = [];
    public List<LeaseBilledAreaFormItem> BilledAreas { get; set; } = [];
    [BindNever]
    public List<LeaseBilledAreaFormItem> SavedBilledAreas { get; set; } = [];
    public bool CanEditBilledArea { get; set; }
    public int TenantId { get; set; }
    public int? SourceTenantId { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DueDateRuleType DueDateRuleType { get; set; } = DueDateRuleType.FixedDayOfMonth;
    public int DueDay { get; set; } = 1;
    public string? Description { get; set; }
    public bool IsRentFree { get; set; }
    public BillingPeriod BillingPeriod { get; set; } = BillingPeriod.Monthly;
    public bool IsTufeIncreaseEnabled { get; set; }
    public decimal? PerformanceBondAmount { get; set; }
    public List<int> ShownPreAllocationIds { get; set; } = [];
    public bool ConfirmPreAllocationRemoval { get; set; }
    public List<LeaseSpaceOptionDto> SelectedSpaces { get; set; } = [];
    public List<LeaseSpaceRootDto> SpaceTreeRoots { get; set; } = [];
    public List<TenantListItemDto> Tenants { get; set; } = [];
    public List<LeaseLineItemInputDto> LeaseLineItems { get; set; } = [];
    public List<DocumentTypeDto> DocumentTypes { get; set; } = [];
}
