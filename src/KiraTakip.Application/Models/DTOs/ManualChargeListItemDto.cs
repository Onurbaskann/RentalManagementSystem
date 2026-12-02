using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos;

public class ManualChargeListItemDto : IChargeSpaceDisplay
{
    public int Id { get; set; }
    public string ChargeNo { get; set; } = string.Empty;
    public int? LeaseId { get; set; }
    public string? LeaseNo { get; set; }
    public string? TenantDisplayName { get; set; }
    public int? SpaceId { get; set; }
    public string? SpaceName { get; set; }
    public string? SpacePath { get; set; }
    public int AreaCount { get; set; }
    public string SpaceDisplay => ChargeSpaceText.Format(SpaceName, AreaCount);
    public string? ChargeTypeCode { get; set; }
    public string? FirstLineItemDescription { get; set; }
    public decimal ExpectedAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public DateTime DueDate { get; set; }
    public ChargeStatus Status { get; set; }
    public string? CancellationNote { get; set; }
    public int TenantId { get; set; }
    public string? TenantCategoryName { get; set; }
}
