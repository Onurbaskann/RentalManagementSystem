using KiraTakip.Domain.Charges;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Models.ViewModels;

public sealed record LeaseExtensionMemberPreviewViewModel(
    string Title,
    LeaseExtensionPreviewDto Preview,
    IReadOnlyDictionary<int, string> SourceSpaceNames);

public sealed class LeaseExtensionPreviewViewModel
{
    public IReadOnlyList<LeaseExtensionMemberPreviewViewModel> Members { get; init; } = [];
    public bool CanOverrideRate { get; init; }
    public bool ShowTitles => Members.Count > 1;
}

public sealed class LeaseRegenerationPreviewViewModel
{
    public RegenerationPreviewDto Preview { get; init; } = null!;
    public IReadOnlyDictionary<int, string> SpaceNames { get; init; } = new Dictionary<int, string>();
    public bool CanOverrideRate { get; init; }

    public IReadOnlyList<RegenerationMonthDto> ProtectedMonths => MonthsOf(ChargeRegenerationClass.Protected);
    public IReadOnlyList<RegenerationMonthDto> TrackedCancelMonths => MonthsOf(ChargeRegenerationClass.TrackedCancel);
    public IReadOnlyList<RegenerationMonthDto> DeletedMonths => MonthsOf(ChargeRegenerationClass.Delete);

    private IReadOnlyList<RegenerationMonthDto> MonthsOf(ChargeRegenerationClass kind)
        => Preview.Months.Where(month => month.Class == kind).OrderBy(month => month.PeriodStart).ToList();
}

public sealed class LeaseRateDecisionCellViewModel
{
    public int LeaseId { get; init; }
    public int LeaseAreaId { get; init; }
    public int ChargeTypeId { get; init; }
    public bool NeedsDecision { get; init; }
    public bool BlocksNotCharged { get; init; }
    public bool CanOverride { get; init; }
    public CalculationMethod? Method { get; init; }
    public decimal? UnitValue { get; init; }
    public decimal? KdvRate { get; init; }
    public bool HasOld { get; init; }
    public CalculationMethod? OldMethod { get; init; }
    public decimal? OldUnitValue { get; init; }
    public decimal? OldKdvRate { get; init; }
    public bool IsRent { get; init; }
    public decimal RentedArea { get; init; }
    public decimal CurrentMonthlyAmount { get; init; }

    public string Key => $"L{LeaseId}A{LeaseAreaId}T{ChargeTypeId}";

    public static LeaseRateDecisionCellViewModel FromExtension(int leaseId, LeaseExtensionRateLineDto line, bool canOverride = true)
    {
        var current = line.Current;
        var useOld = line.HasPreviousSpecific;
        return new LeaseRateDecisionCellViewModel
        {
            LeaseId = leaseId,
            LeaseAreaId = current.LeaseAreaId,
            ChargeTypeId = current.ChargeTypeId,
            NeedsDecision = line.NeedsDecision,
            BlocksNotCharged = line.BlocksExtension,
            CanOverride = canOverride,
            Method = useOld ? line.OldMethod : current.CalculationMethod,
            UnitValue = useOld ? line.OldUnitValue : current.UnitValue,
            KdvRate = useOld ? line.OldKdvRate : current.KdvRate,
            HasOld = CanSuggestFrom(line.OldSource, line.OldUnitValue),
            OldMethod = line.OldMethod,
            OldUnitValue = line.OldUnitValue,
            OldKdvRate = line.OldKdvRate,
            IsRent = string.Equals(current.ChargeTypeCode, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase),
            RentedArea = line.RentedArea,
            CurrentMonthlyAmount = line.CurrentMonthlyAmount
        };
    }

    public static LeaseRateDecisionCellViewModel FromRegeneration(int leaseId, RegenerationRateLineDto line, bool canOverride = true)
    {
        var useOld = line.OldSource == LeaseRateSource.LeaseSpecific;
        return new LeaseRateDecisionCellViewModel
        {
            LeaseId = leaseId,
            LeaseAreaId = line.LeaseAreaId,
            ChargeTypeId = line.ChargeTypeId,
            NeedsDecision = line.NeedsDecision,
            BlocksNotCharged = line.BlocksNotCharged,
            CanOverride = canOverride,
            Method = useOld ? line.OldMethod : line.CurrentMethod,
            UnitValue = useOld ? line.OldUnitValue : line.CurrentUnitValue,
            KdvRate = useOld ? line.OldKdvRate : line.CurrentKdvRate,
            HasOld = CanSuggestFrom(line.OldSource, line.OldUnitValue),
            OldMethod = line.OldMethod,
            OldUnitValue = line.OldUnitValue,
            OldKdvRate = line.OldKdvRate
        };
    }

    public object ToConfig() => new
    {
        key = Key,
        required = NeedsDecision,
        blocks = BlocksNotCharged && CanOverride,
        method = ((int)(Method ?? CalculationMethod.Fixed)).ToString(),
        unit = Format(UnitValue),
        kdv = Format(KdvRate),
        hasOld = HasOld && CanOverride,
        oldMethod = ((int)(OldMethod ?? CalculationMethod.Fixed)).ToString(),
        oldUnit = Format(OldUnitValue),
        oldKdv = Format(OldKdvRate),
        rent = IsRent,
        m2 = ((int)CalculationMethod.M2).ToString(),
        area = Format(RentedArea),
        amount = Format(CurrentMonthlyAmount)
    };

    private static bool CanSuggestFrom(LeaseRateSource? source, decimal? unitValue)
        => unitValue != null && source != null && source != LeaseRateSource.NotCharged;

    private static string Format(decimal? value)
        => value?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
}

public static class RetainedChargeMessage
{
    public const string Prefix = "Ödemesi bulunan aylar iptal edilmedi";
    public const string Suffix = "Bu aylar için gerekirse elle işlem yapın.";

    public static string? Build(IEnumerable<RetainedChargeDto> retained)
    {
        var items = retained
            .OrderBy(item => item.PeriodStart)
            .Select(item => $"{LeaseRateSourceDisplay.Month(item.PeriodStart)} ({item.TotalAmount.ToString("N2", LeaseRateSourceDisplay.TurkishCulture)} ₺)")
            .ToList();
        return items.Count == 0 ? null : $"{Prefix}: {string.Join(", ", items)}. {Suffix}";
    }
}
