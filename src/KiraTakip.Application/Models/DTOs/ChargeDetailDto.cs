using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos;

public class ChargeDetailDto : IChargeSpaceDisplay
{
    public int Id { get; set; }
    public string ChargeNo { get; set; } = string.Empty;
    public int? LeaseId { get; set; }
    public string? LeaseNo { get; set; }
    public int TenantId { get; set; }
    public string TenantDisplayName { get; set; } = string.Empty;
    public int? SpaceId { get; set; }
    public string? SpaceName { get; set; }
    public string? SpacePath { get; set; }
    public int AreaCount { get; set; }
    public string SpaceDisplay => ChargeSpaceText.Format(SpaceName, AreaCount);
    public List<ChargeSpaceRefDto> Spaces { get; set; } = [];
    // Kapsam denetimi için: sözleşmeli tahakkukta yalnız sözleşme alanları, değilse tahakkuk alanı.
    public IReadOnlyList<string> ScopePaths => (LeaseId != null
            ? Spaces.Select(space => space.Path)
            : new[] { SpacePath }.AsEnumerable())
        .Where(path => !string.IsNullOrEmpty(path))
        .Distinct()
        .ToList()!;
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public int PeriodMonths { get; set; } = 1;
    public string PeriodLabel => KiraTakip.Domain.Charges.BillingPeriodLabel.Format(PeriodStart, PeriodEnd, PeriodMonths);
    public DateTime DueDate { get; set; }
    public decimal ExpectedAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public ChargeStatus Status { get; set; }
    public ChargeSourceType SourceType { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<ChargeLineItemDto> LineItems { get; set; } = [];
    public List<PaymentAllocationDto> Allocations { get; set; } = [];
}
