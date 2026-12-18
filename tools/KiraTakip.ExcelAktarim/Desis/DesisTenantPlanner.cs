namespace KiraTakip.ExcelAktarim.Desis;

public static class DesisTenantPlanner
{
    private const int LegalTaxNoLength = 10;
    private const int PersonTaxNoLength = 11;

    public static DesisTenantPlan Build(IEnumerable<DesisTenantRow> rows)
    {
        var plan = new DesisTenantPlan();
        var groups = new Dictionary<string, List<DesisTenantRow>>(StringComparer.Ordinal);
        var order = new List<string>();

        foreach (var row in rows)
        {
            var subject = $"Kiracı satırı {row.RowNumber}";
            var taxNo = CleanTaxNo(row.TaxNo);
            if (taxNo.Length == 0 || (!IsPlaceholder(taxNo) && !IsValidTaxNo(taxNo)))
            {
                plan.Report.Add(new(DesisReportCategory.Rejected, subject, "Kimlik no 10 veya 11 haneli değil ve yer tutucu da değil; aktarılmadı."));
                continue;
            }

            var key = IsPlaceholder(taxNo) ? taxNo.ToUpperInvariant() : taxNo;
            if (!groups.TryGetValue(key, out var list))
            {
                list = [];
                groups[key] = list;
                order.Add(key);
            }

            list.Add(row);
        }

        foreach (var key in order)
            plan.Tenants.Add(BuildTenant(key, groups[key], plan));

        return plan;
    }

    public static DesisTenantInput ResolveInput(DesisPlannedTenant tenant, string tenantNo)
        => new(
            tenant.Name,
            tenant.IsPlaceholderTaxNo ? TenantPlanner.MissingTaxNoFor(tenantNo) : tenant.TaxNo,
            tenant.TaxOffice,
            tenant.Phone,
            tenant.Email ?? TenantPlanner.EmailFor(tenantNo),
            tenant.Address,
            tenant.Kind);

    public static string CleanTaxNo(string? text)
        => string.Concat((text ?? string.Empty).Where(c => !char.IsWhiteSpace(c)));

    public static bool IsPlaceholder(string taxNo)
        => taxNo.StartsWith(DesisConstants.PlaceholderTaxPrefix, StringComparison.OrdinalIgnoreCase);

    public static bool IsValidTaxNo(string taxNo)
        => taxNo.All(char.IsAsciiDigit) && taxNo.Length is LegalTaxNoLength or PersonTaxNoLength;

    public static DesisTenantKind KindOf(string taxNo)
        => !IsPlaceholder(taxNo) && taxNo.Length == PersonTaxNoLength ? DesisTenantKind.Gercek : DesisTenantKind.Tuzel;

    private static DesisPlannedTenant BuildTenant(string key, List<DesisTenantRow> members, DesisTenantPlan plan)
    {
        var placeholder = IsPlaceholder(key);
        var kind = KindOf(key);
        var subject = $"Kiracı (sözleşme {string.Join(", ", members.Where(m => m.ContractId is not null).Select(m => m.ContractId))})";

        var name = First(members, m => m.Title);
        if (name.Length == 0)
            name = key;
        else if (name.Length > ImportConstants.MaxTenantNameLength)
        {
            plan.Report.Add(new(DesisReportCategory.Truncated, subject, $"Ad {ImportConstants.MaxTenantNameLength} karaktere kısaltıldı.", DesisReportTopic.Truncated));
            name = name[..ImportConstants.MaxTenantNameLength];
        }

        var phone = TenantPlanner.CleanPhone(First(members, m => m.Phone));
        if (phone.Length == 0)
        {
            phone = DesisConstants.MissingMarker;
            plan.Report.Add(new(DesisReportCategory.Placeholder, subject, "Telefon yok; yer tutucu yazıldı.", DesisReportTopic.PlaceholderTenant));
        }
        else if (phone.Length > ImportConstants.MaxPhoneLength)
        {
            plan.Report.Add(new(DesisReportCategory.Truncated, subject, $"Telefon {ImportConstants.MaxPhoneLength} karaktere kısaltıldı.", DesisReportTopic.Truncated));
            phone = phone[..ImportConstants.MaxPhoneLength];
        }

        var email = First(members, m => m.Email);
        if (email.Length == 0)
            plan.Report.Add(new(DesisReportCategory.Placeholder, subject, "E-posta yok; eksik-{kiracıNo} deseniyle yer tutucu üretilecek.", DesisReportTopic.PlaceholderTenant));

        var taxOffice = First(members, m => m.TaxOffice);
        if (taxOffice.Length == 0 && kind == DesisTenantKind.Tuzel)
        {
            taxOffice = DesisConstants.MissingMarker;
            plan.Report.Add(new(DesisReportCategory.Placeholder, subject, "Vergi dairesi yok; yer tutucu yazıldı.", DesisReportTopic.PlaceholderTenant));
        }

        var address = First(members, m => m.Address);
        if (address.Length == 0)
        {
            address = DesisConstants.MissingMarker;
            plan.Report.Add(new(DesisReportCategory.Placeholder, subject, "Adres yok; yer tutucu yazıldı.", DesisReportTopic.PlaceholderTenant));
        }

        if (placeholder)
            plan.Report.Add(new(DesisReportCategory.Placeholder, subject, "Kimlik no yer tutucu; yer tutucu vergi no ile aktarılacak.", DesisReportTopic.PlaceholderTenant));

        var tenant = new DesisPlannedTenant
        {
            Key = key,
            Name = name,
            Kind = kind,
            TaxNo = placeholder ? null : key,
            IsPlaceholderTaxNo = placeholder,
            TaxOffice = taxOffice.Length == 0 ? null : taxOffice,
            Phone = phone,
            Email = email.Length == 0 ? null : email,
            Address = address
        };

        foreach (var member in members.Where(m => m.ContractId is not null))
        {
            tenant.ContractIds.Add(member.ContractId!.Value);
            plan.TenantKeyByContract[member.ContractId.Value] = key;
        }

        var variants = members.Select(m => m.Title).Where(t => t.Length > 0 && t != members.First(x => x.Title.Length > 0).Title).Distinct();
        tenant.MergedVariants.AddRange(variants);
        if (tenant.MergedVariants.Count > 0)
            plan.Report.Add(new(DesisReportCategory.Info, subject, $"Aynı kimlik no için {tenant.MergedVariants.Count} farklı unvan yazımı birleştirildi."));

        return tenant;
    }

    private static string First(IEnumerable<DesisTenantRow> rows, Func<DesisTenantRow, string> selector)
        => rows.Select(selector).Select(v => v.Trim()).FirstOrDefault(v => v.Length > 0) ?? string.Empty;
}
