namespace KiraTakip.Models.Dtos.Lease;

public sealed record GetLeaseTufeIncreaseInput(int LeaseId);

public sealed record ApplyLeaseTufeIncreaseInput(
    int LeaseId,
    DateTime AnniversaryDate,
    string? ProtectedSignature);

public sealed record SkipLeaseTufeIncreaseInput(
    int LeaseId,
    DateTime AnniversaryDate);

public sealed record LeaseTufeIncreaseLineDto(
    int LeaseAreaId,
    int ChargeTypeId,
    string ChargeTypeName,
    string SpacePath,
    decimal OldUnitValue,
    decimal? NewUnitValue,
    decimal KdvRate,
    bool IsKept);

public sealed record LeaseTufeIncreasePreviewDto(
    int LeaseId,
    DateTime AnniversaryDate,
    DateTime EffectiveFrom,
    DateTime RegenerationStart,
    int ReferenceYear,
    int ReferenceMonth,
    string ReferenceLabel,
    decimal? Rate,
    string? MissingRateMessage,
    IReadOnlyList<LeaseTufeIncreaseLineDto> Lines,
    IReadOnlyList<RegenerationMonthDto> Months,
    string ProtectedSignature,
    bool RateRowExists)
{
    public bool CanApply => Rate != null && Lines.Count > 0 && !RateRowExists;
    public bool CanSkip => RateRowExists;
}

public sealed record PendingTufeIncreaseDto(
    int LeaseId,
    string LeaseNo,
    string TenantName,
    DateTime AnniversaryDate);
