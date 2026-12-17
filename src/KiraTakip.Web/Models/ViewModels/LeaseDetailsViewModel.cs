using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Models.ViewModels;

public class LeaseDetailsViewModel
{
    public LeaseDetailDto Lease { get; set; } = null!;
    public int? GroupId { get; set; }
    public int RemainingDays { get; set; }
    public decimal MonthlyAmount { get; set; }
    public decimal AnnualAmount { get; set; }
    public bool IsActive { get; set; }
    public double DurationPercentage { get; set; }
    public OccupancyStatus SpaceStatus { get; set; }
    public List<LeaseListItemDto> PreviousLeases { get; set; } = [];
    public List<LeaseListItemDto> TenantOtherLeases { get; set; } = [];
    public List<ChargeListItemDto> Charges { get; set; } = [];
    public bool HasPaymentAccess { get; set; }
    public ParentRateCardViewModel? ParentRate { get; set; }
    public List<ChargeLineItemDto> CurrentLineItems { get; set; } = [];
    public KiraTakip.Models.Dtos.Charge.ChargePeriodDto? CurrentLineItemPeriod { get; set; }
    public decimal? DepositAmount { get; set; }
    public decimal EffectiveVatRate { get; set; }
    public DateTime DefaultRegenerationStartDate { get; set; }
    public DateTime? LastPaidPeriod { get; set; }
    public int UnpaidChargeCount { get; set; }
    public List<DocumentDto> Documents { get; set; } = [];
    public List<DocumentTypeDto> DocumentTypes { get; set; } = [];
    public KiraTakip.Models.Dtos.Lease.LeaseTufeIncreasePreviewDto? TufeIncrease { get; set; }
}
