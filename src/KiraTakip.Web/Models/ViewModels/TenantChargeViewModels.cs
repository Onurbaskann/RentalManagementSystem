using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Dtos.Lease;

namespace KiraTakip.Web.Models.ViewModels;

public class TenantChargeIndexViewModel
{
    public PagedResult<ChargeListItemDto> Charges { get; set; } = new();
    public TenantChargeQueryViewModel Query { get; set; } = new();
    public string Status { get; set; } = "tum";
    public decimal TotalChargeAmount { get; set; }
    public decimal CollectedAmount { get; set; }
    public decimal RemainingDebtAmount { get; set; }
    public decimal OverdueRemainingAmount { get; set; }
    public List<LeaseSpaceOptionDto> Spaces { get; set; } = [];
    public List<int> AvailableYears { get; set; } = [];
    public bool CanReportPayment { get; set; }
    public bool CanStartOnlinePayment { get; set; }
}

public class TenantChargeDetailsViewModel
{
    public ChargeDetailDto Charge { get; set; } = null!;
    public Dictionary<int, List<DocumentDto>> PaymentDocuments { get; set; } = [];
    public bool CanReportPayment { get; set; }
    public bool CanStartOnlinePayment { get; set; }
}

public class TenantChargeQueryViewModel
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 10;
    public string? Q { get; set; }
    public string? Status { get; set; }
    public int? SpaceId { get; set; }
    public string? Source { get; set; }
    public int? Year { get; set; }

    public Dictionary<string, string?> ToQueryDict()
    {
        var values = new Dictionary<string, string?>();
        if (Size != 10) values["size"] = Size.ToString();
        if (!string.IsNullOrWhiteSpace(Q)) values["q"] = Q;
        if (!string.IsNullOrWhiteSpace(Status) && Status != "tum") values["status"] = Status;
        if (SpaceId.HasValue) values["spaceId"] = SpaceId.ToString();
        if (!string.IsNullOrWhiteSpace(Source)) values["source"] = Source;
        if (Year.HasValue) values["year"] = Year.ToString();

        return values;
    }
}

public class TenantChargePaymentFormViewModel
{
    public int ChargeId { get; set; }
    public int? ChargeLineItemId { get; set; }
    public decimal Amount { get; set; }
    public DateTime PaymentDate { get; set; }
    public PaymentChannel PaymentChannel { get; set; } = PaymentChannel.BankTransfer;
    public string? Description { get; set; }
    public IFormFile? Receipt { get; set; }
}
