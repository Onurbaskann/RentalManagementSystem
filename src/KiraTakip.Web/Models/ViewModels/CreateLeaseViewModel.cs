using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Models.ViewModels;

public class CreateLeaseViewModel : ILeaseFormViewModel
{
    public List<int> SpaceIds { get; set; } = [];
    public int TenantId { get; set; }
    public int? SourceTenantId { get; set; }
    public DateTime StartDate { get; set; } = DateTime.Today;
    public DateTime EndDate { get; set; } = DateTime.Today.AddYears(1).AddDays(-1);
    public DueDateRuleType DueDateRuleType { get; set; } = DueDateRuleType.FixedDayOfMonth;
    public int DueDay { get; set; } = 1;
    public string? Description { get; set; }
    public bool IsRentFree { get; set; }
    public List<int> ShownPreAllocationIds { get; set; } = [];
    public bool ConfirmPreAllocationRemoval { get; set; }
    public List<LeaseSpaceOptionDto> SelectedSpaces { get; set; } = [];
    public List<LeaseSpaceRootDto> SpaceTreeRoots { get; set; } = [];
    public List<TenantListItemDto> Tenants { get; set; } = [];
    public List<LeaseLineItemInputDto> LeaseLineItems { get; set; } = [];
    public List<DocumentType> DocumentTypes { get; set; } = [];
}
