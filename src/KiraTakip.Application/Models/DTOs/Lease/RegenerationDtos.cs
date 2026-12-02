using KiraTakip.Domain.Charges;
using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Lease;

public sealed record GetRegenerationPreviewInput(
    int LeaseId,
    DateTime StartDate,
    IReadOnlyCollection<LeaseRateFreezeDecision>? RateDecisions = null);

public sealed record RegenerationMonthDto(
    int ChargeId,
    string ChargeNo,
    DateTime PeriodStart,
    ChargeStatus Status,
    decimal TotalAmount,
    ChargeRegenerationClass Class);

public sealed record RegenerationRateLineDto(
    int LeaseAreaId,
    int SpaceId,
    int ChargeTypeId,
    string ChargeTypeName,
    LeaseRateSource? OldSource,
    CalculationMethod? OldMethod,
    decimal? OldUnitValue,
    decimal? OldKdvRate,
    bool HasNewDecision,
    bool NewNotCharged,
    CalculationMethod? NewMethod,
    decimal? NewUnitValue,
    decimal? NewKdvRate,
    DateTime WindowFrom,
    DateTime? WindowUntilExclusive,
    bool UpdatesExistingRowAtFrom,
    LeaseRateSource? CurrentSource = null,
    CalculationMethod? CurrentMethod = null,
    decimal? CurrentUnitValue = null,
    decimal? CurrentKdvRate = null,
    bool NeedsDecision = false,
    bool BlocksNotCharged = false);

public sealed record RegenerationPreviewDto(
    int LeaseId,
    DateTime StartMonth,
    IReadOnlyList<RegenerationMonthDto> Months,
    IReadOnlyList<RegenerationRateLineDto> Rates,
    string ProtectedSignature);

public sealed record RetainedChargeDto(
    int ChargeId,
    string ChargeNo,
    DateTime PeriodStart,
    ChargeStatus Status,
    decimal TotalAmount);
