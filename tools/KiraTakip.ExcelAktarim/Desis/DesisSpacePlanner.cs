using System.Globalization;
using System.Text.RegularExpressions;
using KiraTakip.Models.Enums;

namespace KiraTakip.ExcelAktarim.Desis;

public static class DesisSpacePlanner
{
    private const decimal Cent = 0.01m;

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private sealed record OwnershipDef(string Text, string Code);

    private sealed record DistrictDef(string Name, string Code);

    private static readonly IReadOnlyList<OwnershipDef> Ownerships =
    [
        new("E.Ü.", "EU"),
        new("HAZ", "HAZ"),
        new("E.Ü.-HAZ", "EU-HAZ")
    ];

    private static readonly IReadOnlyList<DistrictDef> NamedDistricts =
        new[] { "Çeşme", "Bayındır", "Urla", "Karşıyaka", "Bergama", "Ödemiş", "Tire" }
            .Select(n => new DistrictDef(n, Fold(n)))
            .ToList();

    private static readonly DistrictDef DefaultDistrict =
        new(DesisConstants.DefaultDistrictName, Fold(DesisConstants.DefaultDistrictName));

    public static string Fold(string text)
    {
        var upper = text.Trim().ToUpper(Turkish);
        return new string(upper.Select(c => c switch
        {
            'Ç' => 'C', 'Ğ' => 'G', 'İ' => 'I', 'Ö' => 'O', 'Ş' => 'S', 'Ü' => 'U', _ => c
        }).ToArray());
    }

    public static string ExtractInventoryCode(string placeName)
    {
        var token = (placeName ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return token.Any(char.IsDigit) ? token : string.Empty;
    }

    public static (decimal Open, decimal Closed) AreasOf(DesisPlaceRow row)
        => (row.OpenArea ?? 0m, row.ClosedArea ?? 0m);

    public static IReadOnlyList<decimal> SplitEvenly(decimal total, int count)
    {
        var cents = (long)Math.Round(total / Cent, MidpointRounding.AwayFromZero);
        var baseCents = cents / count;
        var remainder = (int)(cents % count);
        var parts = new decimal[count];
        for (var i = 0; i < count; i++)
            parts[i] = (baseCents + (i < remainder ? 1 : 0)) * Cent;

        return parts;
    }

    public static IReadOnlyList<decimal> SplitRent(decimal total, int count)
    {
        var cents = (long)Math.Round(total / Cent, MidpointRounding.AwayFromZero);
        var baseCents = cents / count;
        var parts = new decimal[count];
        for (var i = 0; i < count - 1; i++)
            parts[i] = baseCents * Cent;
        parts[count - 1] = (cents - baseCents * (count - 1)) * Cent;

        return parts;
    }

    public static DesisSpacePlan Build(IEnumerable<DesisPlaceRow> places, IEnumerable<string>? multiPointCodes = null)
    {
        var plan = new DesisSpacePlan();
        var splitCodes = new HashSet<string>(multiPointCodes ?? DesisConstants.MultiPointCodes, ImportRules.TextComparer);
        var nodes = new Dictionary<string, DesisPlannedSpace>(StringComparer.Ordinal);
        var order = new List<DesisPlannedSpace>();

        DesisPlannedSpace Add(DesisPlannedSpace node)
        {
            nodes[node.Key] = node;
            order.Add(node);
            return node;
        }

        var kept = SelectRows(places, plan);

        foreach (var (row, code) in kept)
        {
            var subject = $"Yer {code}";
            var ownership = Ownerships.FirstOrDefault(o => ImportRules.TextComparer.Equals(o.Text, Compact(row.Ownership)));
            if (ownership is null)
            {
                plan.Report.Add(new(DesisReportCategory.Rejected, subject, $"Mülkiyet tanınmıyor ('{row.Ownership}'); aktarılmadı."));
                continue;
            }

            PointSpec? points = null;
            if (splitCodes.Contains(code))
            {
                points = ParsePoints(row.PlaceName, code, out var pointError);
                if (points is null)
                {
                    plan.Report.Add(new(DesisReportCategory.Rejected, subject, $"Çok noktalı kayıt ayrıştırılamadı ({pointError}); aktarılmadı."));
                    continue;
                }
            }

            if (!nodes.TryGetValue(ownership.Code, out var root))
            {
                root = Add(new DesisPlannedSpace
                {
                    Key = ownership.Code, Code = ownership.Code, Name = ownership.Text, TypeName = DesisConstants.OwnershipTypeName,
                    Usage = SpaceUsage.NotRentable, Depth = 0, City = DesisConstants.DefaultCity
                });
            }

            var district = FindDistrict(row.PlaceName, subject, plan, out var assumed);
            var districtKey = $"{root.Key}/{district.Code}";
            if (!nodes.TryGetValue(districtKey, out var districtNode))
            {
                districtNode = Add(new DesisPlannedSpace
                {
                    Key = districtKey, Code = district.Code, Name = district.Name, ParentKey = root.Key,
                    TypeName = DesisConstants.DistrictTypeName, Usage = SpaceUsage.NotRentable, Depth = 1
                });
            }

            var name = row.PlaceName.Trim();
            if (name.Length > ImportConstants.MaxSpaceNameLength)
            {
                plan.Report.Add(new(DesisReportCategory.Truncated, subject, $"Yer adı {ImportConstants.MaxSpaceNameLength} karaktere kısaltıldı.", DesisReportTopic.Truncated));
                name = name[..ImportConstants.MaxSpaceNameLength];
            }

            var spaceCode = code;
            if (spaceCode.Length > ImportConstants.MaxCodeLength)
            {
                plan.Report.Add(new(DesisReportCategory.Truncated, subject, $"Kod {ImportConstants.MaxCodeLength} karaktere kısaltıldı.", DesisReportTopic.Truncated));
                spaceCode = spaceCode[..ImportConstants.MaxCodeLength];
            }

            var (open, closed) = AreasOf(row);
            var total = open + closed;
            var place = Add(new DesisPlannedSpace
            {
                Key = $"{districtKey}/{spaceCode}", Code = spaceCode, Name = name, ParentKey = districtKey,
                TypeName = DesisCatalogPlanner.NormalizeTypeName(row.PlaceType), Usage = SpaceUsage.Rentable,
                Depth = 2, IsDistrictAssumed = assumed, SourceContractId = row.ContractId
            });

            if (total <= 0)
            {
                total = DesisConstants.UnknownAreaPlaceholder;
                place.Attributes[DesisAttributeNames.UnknownAreaCode] = bool.TrueString;
                plan.Report.Add(new(DesisReportCategory.Assumption, subject, $"Alan 0 m²; {DesisConstants.UnknownAreaPlaceholder} m² yer tutucu ve '{DesisConstants.UnknownAreaNote}' işareti.", DesisReportTopic.AreaUnknown));
            }

            place.Area = total;
            SetText(place, DesisAttributeNames.PaftaCode, row.Pafta);
            SetText(place, DesisAttributeNames.AdaCode, row.Ada);
            SetText(place, DesisAttributeNames.ParselCode, row.Parsel);
            SetNumber(place, DesisAttributeNames.OpenAreaCode, row.OpenArea);
            SetNumber(place, DesisAttributeNames.ClosedAreaCode, row.ClosedArea);

            var leaves = new List<string> { place.Key };
            if (points is not null)
                leaves = SplitIntoPoints(place, points, plan, subject, Add);

            if (row.ContractId is { } contractId)
            {
                plan.LeafKeysByContract[contractId] = leaves;
                plan.InventoryCodeByContract[contractId] = code;
            }

            if (row.PlaceCode.Length > 0)
                plan.InventoryCodeByPlaceCode[row.PlaceCode] = code;
            if (row.ContractId is null)
                plan.Report.Add(new(DesisReportCategory.Info, subject, "Sözleşmesiz yer; boş kiralanabilir yer olarak aktarılır."));
        }

        RollUpAreas(order);
        plan.Spaces.AddRange(order.OrderBy(n => n.Depth));
        return plan;
    }

    private static List<(DesisPlaceRow Row, string Code)> SelectRows(IEnumerable<DesisPlaceRow> places, DesisSpacePlan plan)
    {
        var rows = new List<(DesisPlaceRow Row, string Code)>();
        foreach (var row in places)
        {
            var code = ExtractInventoryCode(row.PlaceName);
            if (code.Length == 0)
            {
                plan.Report.Add(new(DesisReportCategory.Rejected, $"Taşınmaz satırı {row.RowNumber}", "Yer adında envanter kodu bulunamadı; aktarılmadı."));
                continue;
            }

            rows.Add((row, code));
        }

        var result = new List<(DesisPlaceRow Row, string Code)>();
        foreach (var group in rows.GroupBy(r => r.Code, ImportRules.TextComparer))
        {
            var members = group.ToList();
            if (members.Count == 1)
            {
                result.Add(members[0]);
                continue;
            }

            var chosen = members.FirstOrDefault(m => m.Row.ContractId is not null);
            if (chosen.Row is null) chosen = members[0];
            result.Add(chosen);
            foreach (var other in members.Where(m => !ReferenceEquals(m.Row, chosen.Row)))
            {
                var bothHaveContract = other.Row.ContractId is not null && chosen.Row.ContractId is not null;
                plan.Report.Add(new(
                    bothHaveContract ? DesisReportCategory.Rejected : DesisReportCategory.Excluded,
                    $"Yer {group.Key}",
                    bothHaveContract
                        ? $"Çift kod: iki kayıt da sözleşmeli; ilki alındı, ikincisi (satır {other.Row.RowNumber}) aktarılmadı."
                        : $"Çift kod: sözleşmesiz kayıt (satır {other.Row.RowNumber}) aktarılmadı.",
                    DesisReportTopic.DuplicateCode));
            }
        }

        return result.OrderBy(r => r.Row.RowNumber).ToList();
    }

    private static string Compact(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static DistrictDef FindDistrict(string placeName, string subject, DesisSpacePlan plan, out bool assumed)
    {
        var tokens = Regex.Matches(placeName, @"\p{L}+").Select(m => Fold(m.Value)).ToList();
        var found = tokens
            .Select(t => NamedDistricts.FirstOrDefault(d => d.Code == t))
            .Where(d => d is not null)
            .DistinctBy(d => d!.Code)
            .ToList();

        if (found.Count == 0 && tokens.Contains(DefaultDistrict.Code))
        {
            assumed = false;
            return DefaultDistrict;
        }

        if (found.Count == 0)
        {
            assumed = true;
            plan.Report.Add(new(DesisReportCategory.Assumption, subject, $"Adında ilçe yok; {DesisConstants.DefaultDistrictName} varsayıldı.", DesisReportTopic.DistrictAssumed));
            return DefaultDistrict;
        }

        assumed = false;
        if (found.Count > 1)
            plan.Report.Add(new(DesisReportCategory.Assumption, subject, $"Adında birden çok ilçe geçiyor; ilki ({found[0]!.Name}) alındı.", DesisReportTopic.MultiDistrict));
        return found[0]!;
    }

    private static void SetText(DesisPlannedSpace node, string code, string value)
    {
        if (value.Length > 0) node.Attributes[code] = value;
    }

    private static void SetNumber(DesisPlannedSpace node, string code, decimal? value)
    {
        if (value is { } number) node.Attributes[code] = number.ToString(CultureInfo.InvariantCulture);
    }

    internal sealed record PointSpec(int Count, IReadOnlyList<string>? Names);

    private static readonly Regex CountPattern = new(@"(\d+)\s*(\([^)]*\)\s*)?ADET", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ListedNamesPattern = new(@"ADET\s*\(([^)]*)\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex NumberedPattern = new(@"(?<!\d)(\d+)\.(?=\S)", RegexOptions.CultureInvariant);

    internal static PointSpec? ParsePoints(string placeName, string code, out string error)
    {
        error = string.Empty;
        var text = placeName.Trim();
        if (text.StartsWith(code, StringComparison.Ordinal)) text = text[code.Length..];

        var countMatch = CountPattern.Match(text);
        int? count = countMatch.Success ? int.Parse(countMatch.Groups[1].Value, CultureInfo.InvariantCulture) : null;

        List<string>? names = null;
        var listed = ListedNamesPattern.Match(text);
        if (listed.Success)
            names = listed.Groups[1].Value.Split('-').Select(n => n.Trim()).ToList();
        else
        {
            var markers = NumberedPattern.Matches(text);
            if (markers.Count >= 2)
            {
                names = [];
                for (var i = 0; i < markers.Count; i++)
                {
                    if (markers[i].Groups[1].Value != (i + 1).ToString(CultureInfo.InvariantCulture))
                    {
                        error = "numaralı liste ardışık değil";
                        return null;
                    }

                    var from = markers[i].Index + markers[i].Length;
                    var to = i + 1 < markers.Count ? markers[i + 1].Index : text.Length;
                    names.Add(text[from..to].Trim());
                }
            }
        }

        if (names is not null && names.Any(n => n.Length == 0))
        {
            error = "boş nokta adı";
            return null;
        }

        if (names is not null && count is { } declared && declared != names.Count)
        {
            error = $"adet {declared}, ad sayısı {names.Count}";
            return null;
        }

        var total = names?.Count ?? count;
        if (total is not >= 2)
        {
            error = "nokta sayısı bulunamadı";
            return null;
        }

        return new PointSpec(total.Value, names);
    }

    private static List<string> SplitIntoPoints(
        DesisPlannedSpace parent, PointSpec spec, DesisSpacePlan plan, string subject,
        Func<DesisPlannedSpace, DesisPlannedSpace> add)
    {
        var parts = SplitEvenly(parent.Area, spec.Count);
        parent.Usage = SpaceUsage.NotRentable;
        var keys = new List<string>();
        for (var i = 0; i < spec.Count; i++)
        {
            var pointCode = $"{parent.Code}-{i + 1}";
            var named = spec.Names is not null;
            var pointName = named
                ? $"{parent.Code} {parent.TypeName} \u2013 {spec.Names![i]}"
                : $"{parent.Code} {parent.TypeName} {i + 1}";
            if (pointName.Length > ImportConstants.MaxSpaceNameLength)
                pointName = pointName[..ImportConstants.MaxSpaceNameLength];
            var point = add(new DesisPlannedSpace
            {
                Key = $"{parent.Key}/{pointCode}", Code = pointCode, Name = pointName, ParentKey = parent.Key,
                TypeName = parent.TypeName, Usage = SpaceUsage.Rentable, Depth = parent.Depth + 1, Area = parts[i]
            });
            point.Attributes[DesisAttributeNames.LocationCode] = named ? spec.Names![i] : DesisConstants.MissingMarker;
            keys.Add(point.Key);
        }

        plan.Report.Add(new(DesisReportCategory.Info, subject, $"{spec.Count} noktaya bölündü; m² kuruş farkı ilk noktalara dağıtıldı."));
        return keys;
    }

    private static void RollUpAreas(List<DesisPlannedSpace> order)
    {
        foreach (var depth in new[] { 1, 0 })
        {
            foreach (var node in order.Where(n => n.Depth == depth))
                node.Area = order.Where(c => c.ParentKey == node.Key).Sum(c => c.Area);
        }
    }
}
