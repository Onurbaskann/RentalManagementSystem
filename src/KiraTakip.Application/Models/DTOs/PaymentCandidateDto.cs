using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos;

public class PaymentCandidateDto
{
    public int Id { get; set; }
    public string PaymentNo { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime PaymentDate { get; set; }
    public PaymentStatus Status { get; set; }
    public string TenantDisplayName { get; set; } = string.Empty;
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public int PeriodMonths { get; set; } = 1;
    public string PeriodLabel => KiraTakip.Domain.Charges.BillingPeriodLabel.Format(PeriodStart, PeriodEnd, PeriodMonths);
}
