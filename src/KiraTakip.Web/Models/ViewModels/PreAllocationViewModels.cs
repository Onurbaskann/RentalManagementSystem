using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Space;

namespace KiraTakip.Web.Models.ViewModels;

public class PreAllocationIndexViewModel
{
    public PagedResult<PreAllocationDto> Page { get; set; } = null!;
    public TableQuery Query { get; set; } = new();
    public PreAllocationDisplayStatus? Status { get; set; }
    public int? SpaceRootId { get; set; }
    public List<SpaceTreeRow> Roots { get; set; } = [];
    public List<TenantListItemDto> Tenants { get; set; } = [];
}

public class CreatePreAllocationViewModel
{
    public int SpaceId { get; set; }
    public bool SpaceLocked { get; set; }
    public int TenantId { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public DateTime? HoldUntil { get; set; }
    public List<SpaceOptionDto> Spaces { get; set; } = [];
    public List<TenantListItemDto> Tenants { get; set; } = [];
}
