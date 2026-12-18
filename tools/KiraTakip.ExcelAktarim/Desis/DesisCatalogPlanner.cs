using System.Globalization;
using KiraTakip.Models.Enums;

namespace KiraTakip.ExcelAktarim.Desis;

public static class DesisCatalogPlanner
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static DesisCatalogPlan Build(IEnumerable<DesisPlaceRow> places, IEnumerable<DesisCpiRateRow> cpiRates)
    {
        var plan = new DesisCatalogPlan
        {
            TenantCategoryCode = DesisConstants.TenantCategoryCode,
            TenantCategoryName = DesisConstants.TenantCategoryName,
            SectorCode = DesisConstants.SectorCode,
            SectorName = DesisConstants.MissingMarker,
            RequiredVatRatePercent = DesisConstants.VatRatePercent,
            DocumentType = new DesisDocumentTypeDef(
                DesisConstants.DocumentTypeName, DesisConstants.DocumentExtension, DesisConstants.DocumentMaxBytes, false)
        };

        plan.SpaceTypes.Add(new(DesisConstants.OwnershipTypeCode, DesisConstants.OwnershipTypeName, SpaceUsage.NotRentable));
        plan.SpaceTypes.Add(new(DesisConstants.DistrictTypeCode, DesisConstants.DistrictTypeName, SpaceUsage.NotRentable));
        foreach (var name in places
                     .Select(p => NormalizeTypeName(p.PlaceType))
                     .Where(n => n.Length > 0)
                     .Distinct(ImportRules.TextComparer))
            plan.SpaceTypes.Add(new(TypeCode(name), name, SpaceUsage.Rentable));

        plan.Attributes.Add(new(DesisAttributeNames.PaftaCode, DesisAttributeNames.Pafta, AttributeDataType.Text));
        plan.Attributes.Add(new(DesisAttributeNames.AdaCode, DesisAttributeNames.Ada, AttributeDataType.Text));
        plan.Attributes.Add(new(DesisAttributeNames.ParselCode, DesisAttributeNames.Parsel, AttributeDataType.Text));
        plan.Attributes.Add(new(DesisAttributeNames.OpenAreaCode, DesisAttributeNames.OpenArea, AttributeDataType.Number));
        plan.Attributes.Add(new(DesisAttributeNames.ClosedAreaCode, DesisAttributeNames.ClosedArea, AttributeDataType.Number));
        plan.Attributes.Add(new(DesisAttributeNames.UnknownAreaCode, DesisAttributeNames.UnknownArea, AttributeDataType.Boolean));
        plan.Attributes.Add(new(DesisAttributeNames.LocationCode, DesisAttributeNames.Location, AttributeDataType.Text));

        var seen = new HashSet<(int, int)>();
        foreach (var rate in cpiRates)
        {
            if (rate.Year is not { } year || rate.Month is not { } month || rate.Percent is not { } percent)
            {
                plan.Report.Add(new(DesisReportCategory.Excluded, $"TÜFE satırı {rate.RowNumber}", "Yıl, ay veya oran okunamadı; aktarılmadı."));
                continue;
            }

            if (!seen.Add((year, month)))
            {
                plan.Report.Add(new(DesisReportCategory.Excluded, $"TÜFE satırı {rate.RowNumber}", $"{year}/{month:00} ikinci kez geçiyor; ilki alındı."));
                continue;
            }

            plan.CpiRates.Add(new(DesisConstants.TufeReferenceName, year, month, percent, rate.Active ?? true));
        }

        return plan;
    }

    public static string NormalizeTypeName(string? raw)
    {
        var name = string.Join(' ', (raw ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return ImportRules.TextComparer.Equals(name, DesisConstants.DistrictCafeTypeName)
            ? DesisConstants.CafeTypeName
            : name;
    }

    public static string TypeCode(string name)
    {
        var upper = name.ToUpper(Turkish);
        var chars = upper.Select(c => c switch
        {
            'Ç' => 'C', 'Ğ' => 'G', 'İ' => 'I', 'I' => 'I', 'Ö' => 'O', 'Ş' => 'S', 'Ü' => 'U',
            _ => c
        });
        var code = new string(chars.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());
        return string.Join('_', code.Split('_', StringSplitOptions.RemoveEmptyEntries));
    }
}
