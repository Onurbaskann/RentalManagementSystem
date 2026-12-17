using KiraTakip.Domain.Charges;
using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Lease;

public sealed record GetRegenerationPreviewInput(
    int LeaseId,
    DateTime StartDate);

public sealed record RegenerationMonthDto(
    int ChargeId,
    string ChargeNo,
    DateTime PeriodStart,
    ChargeStatus Status,
    decimal TotalAmount,
    ChargeRegenerationClass Class,
    DateTime? PeriodEnd = null,
    int PeriodMonths = 1)
{
    public string PeriodLabel => KiraTakip.Domain.Charges.BillingPeriodLabel.Format(PeriodStart, PeriodEnd ?? PeriodStart, PeriodMonths);
}

public sealed record RegenerationRateLineDto(
    int LeaseAreaId,
    int SpaceId,
    int ChargeTypeId,
    string ChargeTypeName,
    LeaseRateSource? OldSource,
    CalculationMethod? OldMethod,
    decimal? OldUnitValue,
    decimal? OldKdvRate,
    DateTime WindowFrom,
    DateTime? WindowUntilExclusive,
    bool UpdatesExistingRowAtFrom,
    LeaseRateSource? CurrentSource = null,
    CalculationMethod? CurrentMethod = null,
    decimal? CurrentUnitValue = null,
    decimal? CurrentKdvRate = null,
    bool NeedsDecision = false,
    bool BlocksNotCharged = false,
    LeaseRateSource? NextSource = null,
    CalculationMethod? NextMethod = null,
    decimal? NextUnitValue = null,
    decimal? NextKdvRate = null)
{
    public bool NextNotCharged => NextSource == LeaseRateSource.NotCharged;
}

public sealed record RegenerationPreviewDto(
    int LeaseId,
    DateTime StartMonth,
    IReadOnlyList<RegenerationMonthDto> Months,
    IReadOnlyList<RegenerationRateLineDto> Rates,
    string ProtectedSignature,
    IReadOnlyList<string>? StoreMessages = null);

public sealed record RetainedChargeDto(
    int ChargeId,
    string ChargeNo,
    DateTime PeriodStart,
    ChargeStatus Status,
    decimal TotalAmount);
