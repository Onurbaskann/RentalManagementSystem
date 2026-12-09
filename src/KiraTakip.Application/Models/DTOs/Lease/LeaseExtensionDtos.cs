using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Lease;

public sealed record GetLeaseExtensionPreviewInput(int LeaseId, DateTime NewEndDate);

public sealed record LeaseExtensionRateLineDto(
    LeaseRateFreezeLine Current,
    LeaseRateSource? OldSource,
    CalculationMethod? OldMethod,
    decimal? OldUnitValue,
    decimal? OldKdvRate,
    bool UpdatesExistingRowAtEffectiveFrom,
    bool NeedsDecision,
    decimal RentedArea,
    decimal CurrentMonthlyAmount)
{
    public bool HasOldRate => OldSource != null;

    public bool HasPreviousSpecific => OldSource == LeaseRateSource.LeaseSpecific;

    public bool BlocksExtension => NeedsDecision && Current.BlocksApproval;
}

public sealed record LeaseExtensionPreviewDto(
    int LeaseId,
    DateTime OldEndDate,
    DateTime NewEndDate,
    DateTime EffectiveFrom,
    int FreezeYear,
    IReadOnlyList<LeaseExtensionRateLineDto> Lines,
    IReadOnlyList<string>? StoreMessages = null);

public sealed record LeaseGroupExtensionPreviewDto(
    int GroupId,
    IReadOnlyList<LeaseExtensionPreviewDto> Leases);
