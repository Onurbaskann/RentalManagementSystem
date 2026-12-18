namespace KiraTakip.ExcelAktarim.Desis;

public enum DesisMappingKind { Space = 1, Tenant = 2, Lease = 3, Payment = 4, Document = 5 }

public sealed record DesisMapping(DesisMappingKind Kind, string DesisId, string SystemId, string? Note = null);

public sealed record DesisRejectedLease(int ContractId, string Reason);

public sealed record DesisUnloadedDocument(int ContractId, string FileName, string Reason);

public sealed record DesisUnapprovedPayment(int ContractId, string PaymentRef, decimal Amount, string Reason);

public sealed record DesisEndedLease(int ContractId, string Reason);

public sealed class DesisRunResult
{
    public List<DesisReportLine> PlannerReport { get; } = [];
    public List<DesisMapping> Mappings { get; } = [];
    public List<DesisRejectedLease> RejectedLeases { get; } = [];
    public List<DesisReportLine> Differences { get; } = [];
    public List<DesisUnloadedDocument> UnloadedDocuments { get; } = [];
    public List<DesisUnapprovedPayment> UnapprovedPayments { get; } = [];
    public List<DesisEndedLease> EndedLeases { get; } = [];
}
