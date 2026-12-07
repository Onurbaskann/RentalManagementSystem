using System.Globalization;

namespace KiraTakip.ExcelAktarim;

public sealed class PlannedTenant
{
    public required string Name { get; init; }
    public required CategoryDef Category { get; init; }
    public required string Phone { get; init; }
    public List<string> MergedVariants { get; } = [];
    public List<int> SourceRows { get; } = [];
}

public sealed class TenantPlan
{
    public List<PlannedTenant> Tenants { get; } = [];
    public List<string> Warnings { get; } = [];
}

public static class TenantPlanner
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static string NormalizeFirm(string name)
        => string.Concat(name.ToUpper(Turkish).Where(char.IsLetterOrDigit));

    public static string CleanPhone(string phone)
        => string.Concat(phone.Where(c => !char.IsWhiteSpace(c)));

    public static string EmailFor(string tenantNo)
        => $"eksik-{tenantNo}@{ImportConstants.EmailDomain}";

    // Excel'de vergi no yok; servis 10 haneli benzersiz rakam ister. "0000" + kiracı no rakamları (KRC-000001 → 0000000001): gerçek VKN olmadığı belli, sonradan düzenlenir.
    public static string MissingTaxNoFor(string tenantNo)
    {
        const int digitCount = 6;
        var digits = string.Concat(tenantNo.Where(char.IsAsciiDigit));
        if (digits.Length is 0 or > digitCount)
            throw new InvalidOperationException($"Kiracı no vergi no yer tutucusuna çevrilemedi: {tenantNo}");
        return ImportConstants.MissingTaxNoPrefix + digits.PadLeft(digitCount, '0');
    }

    public static TenantPlan Build(IEnumerable<FirmRow> rows)
    {
        var plan = new TenantPlan();
        var groups = new Dictionary<string, List<FirmRow>>(StringComparer.Ordinal);
        var order = new List<string>();

        foreach (var row in rows.Where(r => r.Firm.Length > 0))
        {
            var key = NormalizeFirm(row.Firm);
            if (key.Length == 0)
            {
                plan.Warnings.Add($"Satır {row.RowNumber}: firma adı harf/rakam içermiyor ('{row.Firm}'), atlandı.");
                continue;
            }

            if (!groups.TryGetValue(key, out var list))
            {
                list = [];
                groups[key] = list;
                order.Add(key);
            }

            list.Add(row);
        }

        foreach (var key in order)
        {
            var members = groups[key];
            var name = members[0].Firm;
            if (name.Length > ImportConstants.MaxTenantNameLength)
            {
                plan.Warnings.Add($"Satır {members[0].RowNumber}: firma adı {ImportConstants.MaxTenantNameLength} karaktere kısaltıldı.");
                name = name[..ImportConstants.MaxTenantNameLength];
            }

            var categories = members.Where(m => m.Category is not null).Select(m => m.Category!).DistinctBy(c => c.Code).ToList();
            var category = categories.FirstOrDefault() ?? ImportRules.MissingCategory;
            if (categories.Count == 0)
                plan.Warnings.Add($"{name}: KİRACI TİPİ boş veya tanınmıyor, kategori '{ImportConstants.MissingMarker}' olarak alındı.");
            if (categories.Count > 1)
                plan.Warnings.Add($"{name}: farklı kiracı tipleri var ({string.Join(", ", categories.Select(c => c.Name))}); ilk dolu olan '{category.Name}' alındı.");

            var phone = members.Select(m => CleanPhone(m.Phone)).FirstOrDefault(p => p.Length > 0);
            if (phone is null)
                phone = ImportConstants.MissingMarker;
            else if (phone.Length > ImportConstants.MaxPhoneLength)
            {
                plan.Warnings.Add($"{name}: telefon {ImportConstants.MaxPhoneLength} karaktere kısaltıldı.");
                phone = phone[..ImportConstants.MaxPhoneLength];
            }

            var tenant = new PlannedTenant { Name = name, Category = category, Phone = phone };
            tenant.SourceRows.AddRange(members.Select(m => m.RowNumber));
            tenant.MergedVariants.AddRange(members.Select(m => m.Firm).Where(f => f != members[0].Firm).Distinct());
            plan.Tenants.Add(tenant);
        }

        return plan;
    }
}
