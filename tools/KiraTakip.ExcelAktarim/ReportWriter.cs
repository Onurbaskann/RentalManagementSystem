using System.Globalization;
using System.Text;

namespace KiraTakip.ExcelAktarim;

public static class ReportWriter
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    public static IReadOnlyList<string> Write(string outDirectory, ImportPlan plan, DbSnapshot? snapshot)
    {
        Directory.CreateDirectory(outDirectory);
        var files = new List<(string Name, string Content)>
        {
            ("plan-ozeti.txt", Summary(plan, snapshot)),
            ("agac.txt", Tree(plan)),
            ("kiracilar.txt", Tenants(plan)),
            ("atlananlar.txt", Skipped(plan)),
            ("belirsiz-alanlar.txt", Ambiguous(plan)),
            ("uyarilar.txt", Warnings(plan, snapshot))
        };

        var paths = new List<string>();
        foreach (var (name, content) in files)
        {
            var path = Path.Combine(outDirectory, name);
            File.WriteAllText(path, content, Utf8);
            paths.Add(path);
        }

        return paths;
    }

    public static string Summary(ImportPlan plan, DbSnapshot? snapshot)
    {
        var sb = new StringBuilder();
        var all = plan.Spaces.All.ToList();
        sb.AppendLine("PLAN ÖZETİ");
        sb.AppendLine($"Excel veri satırı (boş hariç): {plan.Parse.DataRowCount}");
        sb.AppendLine($"Atlanan satır: {plan.Skipped.Count}");
        sb.AppendLine($"Belirsiz kod (alan oluşturulmadı, firmalar kiracı): {plan.Spaces.Ambiguous.Count} kod, {plan.Spaces.Ambiguous.Sum(a => a.Rows.Count)} satır");
        sb.AppendLine($"Alan sayısı (toplam): {all.Count}");
        sb.AppendLine($"  Bina: {all.Count(s => s.Role == PlannedRole.Building)}");
        sb.AppendLine($"  Kat: {all.Count(s => s.Role == PlannedRole.Storey)}");
        sb.AppendLine($"  Grup üst alanı: {all.Count(s => s.Role == PlannedRole.Group)}");
        sb.AppendLine($"  Bölüm: {all.Count(s => s.Role == PlannedRole.Unit)}");
        sb.AppendLine("Türe göre alan sayısı:");
        foreach (var group in all.GroupBy(s => s.Kind).OrderBy(g => g.Key))
            sb.AppendLine($"  {ImportRules.TypeOf(group.Key).Name}: {group.Count()}");
        sb.AppendLine($"Adres kaydı: {all.Count(s => s.Address is not null)}");
        sb.AppendLine($"Kiracı sayısı: {plan.Tenants.Tenants.Count}");
        sb.AppendLine($"Birleştirilen firma varyantı: {plan.Tenants.Tenants.Sum(t => t.MergedVariants.Count)}");
        sb.AppendLine("Kiracı kategorisine göre:");
        foreach (var group in plan.Tenants.Tenants.GroupBy(t => t.Category.Code))
            sb.AppendLine($"  {group.First().Category.Name}: {group.Count()}");
        sb.AppendLine($"Uyarı sayısı: {plan.Warnings.Count}");
        sb.AppendLine($"Hata sayısı: {plan.Errors.Count}");

        if (snapshot is null)
            return sb.ToString();

        sb.AppendLine();
        sb.AppendLine("VERİTABANI DURUMU (yalnız okuma)");
        if (snapshot.Error is not null)
        {
            sb.AppendLine($"Okunamadı: {snapshot.Error}");
            return sb.ToString();
        }

        sb.AppendLine($"Mevcut alan: {snapshot.SpaceCount} (apply ile silinir)");
        sb.AppendLine($"Mevcut kiracı: {snapshot.TenantCount} (apply ile silinir)");
        var neededKinds = all.Select(s => s.Kind).Distinct().ToHashSet();
        var missingTypes = ImportRules.SpaceTypes
            .Where(t => neededKinds.Contains(t.Kind) && !snapshot.SpaceTypeCodes.Contains(t.Code))
            .Select(t => $"{t.Name} ({t.Code})")
            .ToList();
        sb.AppendLine($"Oluşturulacak alan türleri: {(missingTypes.Count == 0 ? "yok" : string.Join(", ", missingTypes))}");
        var missingCategories = plan.Tenants.Tenants.Select(t => t.Category).DistinctBy(c => c.Code)
            .Where(c => !snapshot.HasCategory(c))
            .Select(c => $"{c.Name} ({c.Code})")
            .ToList();
        sb.AppendLine($"Oluşturulacak kiracı kategorileri: {(missingCategories.Count == 0 ? "yok" : string.Join(", ", missingCategories))}");
        return sb.ToString();
    }

    public static string Tree(ImportPlan plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ALAN AĞACI  (kod | ad | tür | m²)");
        foreach (var root in plan.Spaces.Roots)
            AppendNode(sb, root);
        return sb.ToString();
    }

    private static void AppendNode(StringBuilder sb, PlannedSpace node)
    {
        var indent = new string(' ', node.Depth * 2);
        var address = node.Address is null ? string.Empty : $" | adres: {node.Address.Street}";
        var description = node.Description is null ? string.Empty : $" | {node.Description}";
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"{indent}{node.Code} | {node.Name} | {ImportRules.TypeOf(node.Kind).Name} | {node.Area:0.00}{address}{description}"));
        foreach (var child in node.Children)
            AppendNode(sb, child);
    }

    public static string Tenants(ImportPlan plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("KİRACILAR  (ad | kategori | telefon)");
        foreach (var tenant in plan.Tenants.Tenants)
        {
            sb.AppendLine($"{tenant.Name} | {tenant.Category.Name} | {tenant.Phone}");
            if (tenant.MergedVariants.Count > 0)
                sb.AppendLine($"    birleştirilen varyantlar: {string.Join(" ; ", tenant.MergedVariants)}");
        }

        return sb.ToString();
    }

    public static string Skipped(ImportPlan plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ATLANANLAR  (satır no | neden | bina / kat / kod | firma)");
        var rows = plan.Parse.Rows.ToDictionary(r => r.RowNumber);
        foreach (var skipped in plan.Skipped)
        {
            var detail = rows.TryGetValue(skipped.RowNumber, out var row)
                ? $" | {row.Building.ExcelName} / {row.Floor.ExcelName} / {row.Code} | {row.Firm}"
                : string.Empty;
            sb.AppendLine($"{skipped.RowNumber} | {skipped.Reason}{detail}");
        }
        return sb.ToString();
    }

    public static string Ambiguous(ImportPlan plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("BELİRSİZ ALANLAR  (aynı katta aynı kod birden çok satırda; alan oluşturulmadı, firmalar kiracı olarak aktarıldı)");
        foreach (var item in plan.Spaces.Ambiguous)
        {
            sb.AppendLine($"{item.Building.ExcelName} / {item.Floor.ExcelName} / {item.Code}  ({item.Rows.Count} satır)");
            foreach (var row in item.Rows)
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"    satır {row.RowNumber} | {row.Firm} | kiralanabilir m²: {row.Rentable:0.00} | toplam brüt m²: {row.TotalGross:0.00}"));
        }

        return sb.ToString();
    }

    public static string Warnings(ImportPlan plan, DbSnapshot? snapshot)
    {
        var sb = new StringBuilder();
        sb.AppendLine("UYARILAR");
        foreach (var warning in plan.Warnings)
            sb.AppendLine(warning);
        if (snapshot?.Error is not null)
            sb.AppendLine($"Veritabanı okunamadı: {snapshot.Error}");
        if (plan.Errors.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("HATALAR (apply çalışmaz)");
            foreach (var error in plan.Errors)
                sb.AppendLine(error);
        }

        return sb.ToString();
    }
}
