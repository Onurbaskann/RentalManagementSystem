using KiraTakip.Models.Common;

namespace KiraTakip.Models.Dtos.ManualCharge;

public record GetManualChargesPageInput(
    TableQuery Query,
    string? Relation = null,
    int? LeaseId = null);

public record CreateManualChargeInput(
    int TenantId,
    int? LeaseId,
    int SpaceId,
    int ChargeTypeId,
    string Description,
    decimal Amount,
    bool IsVatApplied,
    decimal VatRate,
    DateTime DueDate,
    string? Note);

public record CancelManualChargeInput(
    int ChargeId,
    string Reason);
