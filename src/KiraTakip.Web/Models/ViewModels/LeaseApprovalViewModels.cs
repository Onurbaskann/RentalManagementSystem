using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Models.ViewModels;

/// <summary>Onay modalındaki eksik tarife satırının kullanıcı kararı (POST'ta düz liste olarak gelir).</summary>
public sealed class LeaseRateDecisionFormModel
{
    public int LeaseId { get; set; }
    public int LeaseAreaId { get; set; }
    public int ChargeTypeId { get; set; }
    public bool NotCharged { get; set; }
    public CalculationMethod? CalculationMethod { get; set; }
    public decimal? UnitValue { get; set; }
    public decimal? KdvRate { get; set; }

    public LeaseRateFreezeDecision ToDecision()
        => NotCharged
            ? new LeaseRateFreezeDecision(LeaseAreaId, ChargeTypeId, true)
            : new LeaseRateFreezeDecision(LeaseAreaId, ChargeTypeId, false, CalculationMethod, UnitValue, KdvRate);
}

public static class LeaseRateDecisionMapper
{
    public static IReadOnlyList<LeaseRateFreezeDecision> ToDecisions(IEnumerable<LeaseRateDecisionFormModel>? forms)
        => (forms ?? []).Select(form => form.ToDecision()).ToList();

    public static IReadOnlyDictionary<int, IReadOnlyList<LeaseRateFreezeDecision>> ToDecisionsByLease(
        IEnumerable<LeaseRateDecisionFormModel>? forms)
        => (forms ?? [])
            .GroupBy(form => form.LeaseId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<LeaseRateFreezeDecision>)group.Select(form => form.ToDecision()).ToList());
}

public sealed class LeaseApprovalPreviewViewModel
{
    public LeaseApprovalPreviewDto Preview { get; set; } = null!;
    public IReadOnlyDictionary<int, string> SourceSpaceNames { get; set; } = new Dictionary<int, string>();
    public bool HasBlockers => Preview.BlockingMessages.Count > 0;
    public int MissingCount => Preview.Plan.MissingLines.Count;
}

public sealed class LeaseGroupApprovalPreviewViewModel
{
    public IReadOnlyList<LeaseApprovalPreviewViewModel> Members { get; set; } = [];
    public bool HasBlockers => Members.Any(member => member.HasBlockers);
}

public static class LeaseRateSourceDisplay
{
    public const string Missing = "Tarifesi bulunamadı";
    public const string NotCharged = "Kesilmeyecek";
    public const string LeaseSpecific = "Sözleşmeye özel";
    public const string FallbackSpaceName = "Üst alan";

    public static string Source(LeaseRateFreezeLine line, int freezeYear, IReadOnlyDictionary<int, string> spaceNames)
        => line.Source switch
        {
            null => Missing,
            LeaseRateSource.LeaseSpecific => LeaseSpecific,
            LeaseRateSource.SpaceRate => $"Alan tarifesi: {SpaceName(line, spaceNames)}",
            LeaseRateSource.GeneralRate => $"Genel tarife {freezeYear}",
            _ => NotCharged
        };

    public static string Method(CalculationMethod? method)
        => method == null ? "-" : SpaceDisplay.Method(method.Value);

    public static string SourceOnly(LeaseRateSource? source)
        => source switch
        {
            null => "-",
            LeaseRateSource.LeaseSpecific => LeaseSpecific,
            LeaseRateSource.SpaceRate => "Alan tarifesi",
            LeaseRateSource.GeneralRate => "Genel tarife",
            _ => NotCharged
        };

    public static string Price(LeaseRateSource? source, CalculationMethod? method, decimal? unitValue, decimal? kdvRate)
        => source == LeaseRateSource.NotCharged
            ? NotCharged
            : method == null || unitValue == null
                ? "-"
                : $"{Method(method)}: {unitValue.Value.ToString("N2", TurkishCulture)} ₺ · KDV %{(kdvRate ?? 0).ToString("N2", TurkishCulture)}";

    public static string Month(DateTime date) => date.ToString("MMMM yyyy", TurkishCulture);

    public static readonly System.Globalization.CultureInfo TurkishCulture = new("tr-TR");

    private static string SpaceName(LeaseRateFreezeLine line, IReadOnlyDictionary<int, string> spaceNames)
        => line.SourceSpaceId is { } id && spaceNames.TryGetValue(id, out var name)
            ? name
            : line.SourceSpaceId == line.SpaceId ? line.AreaName : FallbackSpaceName;
}

public static class LeaseRateDecisionValidation
{
    public const string Field = "RateDecisions";

    public static void AddErrors(IEnumerable<LeaseRateDecisionFormModel>? forms, List<KiraTakip.Infrastructure.Validation.ValidationError> errors)
    {
        foreach (var form in (forms ?? []).Where(form => !form.NotCharged))
        {
            if (form.CalculationMethod is not (CalculationMethod.Fixed or CalculationMethod.M2))
                errors.Add(new KiraTakip.Infrastructure.Validation.ValidationError("Özel fiyat için hesaplama yöntemi seçin.", Field));
            if (form.UnitValue is not { } unitValue || !KiraTakip.Domain.Pricing.RateValueInputRules.IsValidUnitValue(unitValue))
                errors.Add(new KiraTakip.Infrastructure.Validation.ValidationError(KiraTakip.Domain.Pricing.RateValueInputRules.InvalidUnitValueMessage, Field));
            if (form.KdvRate is null or < 0 or > 100)
                errors.Add(new KiraTakip.Infrastructure.Validation.ValidationError(KiraTakip.Domain.Financial.VatPolicy.InvalidRateMessage, Field));
        }
    }
}
