using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Models.ViewModels;

public class TenantLeaseDetailsViewModel
{
    public LeaseDetailDto Lease { get; set; } = null!;
    public int RemainingDays { get; set; }
    public decimal MonthlyAmount { get; set; }
    public decimal AnnualAmount { get; set; }
    public bool IsActive { get; set; }
    public double DurationPercentage { get; set; }
    public OccupancyStatus UnitStatus { get; set; }
    public List<ChargeListItemDto> Charges { get; set; } = [];
    public bool HasChargeAccess { get; set; }
    public List<ChargeLineItemDto> CurrentLineItems { get; set; } = [];
    public KiraTakip.Models.Dtos.Charge.ChargePeriodDto? CurrentLineItemPeriod { get; set; }
    public decimal? DepositAmount { get; set; }
    public decimal EffectiveVatRate { get; set; }
    public List<DocumentDto> Documents { get; set; } = [];
    public List<DocumentTypeDto> DocumentTypes { get; set; } = [];
}
