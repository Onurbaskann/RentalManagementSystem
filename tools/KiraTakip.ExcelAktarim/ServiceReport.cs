using System.Text;

namespace KiraTakip.ExcelAktarim;

public static class ServiceReport
{
    public const string RejectionFile = "servis-reddi.txt";

    public static string Rejections(ImportOutcome outcome)
    {
        var sb = new StringBuilder();
        sb.AppendLine("SERVİS REDDİ");
        sb.AppendLine($"Reddedilen kayıt: {outcome.Rejections.Count} (atlanan alan: {outcome.SkippedSpaces})");
        foreach (var r in outcome.Rejections)
            sb.AppendLine($"{r.Kind} | satır {r.Rows} | {r.Subject} | {r.Message}");
        return sb.ToString();
    }

    public static string Result(string title, ImportPlan plan, ImportOutcome outcome)
    {
        var c = outcome.Counts;
        var sb = new StringBuilder();
        sb.AppendLine(title);
        sb.AppendLine($"Alan: {c.Spaces} (plan: {plan.Spaces.All.Count()})");
        sb.AppendLine($"Alan adresi: {c.Addresses}");
        sb.AppendLine($"Alan tarihçesi: {c.Histories}");
        sb.AppendLine($"Kiracı: {c.Tenants} (plan: {plan.Tenants.Tenants.Count})");
        sb.AppendLine($"Kiracı kullanıcısı: {c.TenantUsers}");
        sb.AppendLine($"Yeni oluşturulan alan türü: {c.SpaceTypes}");
        sb.AppendLine($"Yeni oluşturulan kiracı kategorisi: {c.Categories}");
        sb.AppendLine($"Servis reddi: {outcome.Rejections.Count}");
        sb.AppendLine(outcome.Committed
            ? "Durum: COMMIT edildi."
            : outcome.Rejections.Count > 0
                ? "Durum: GERİ ALINDI (servis reddi var; kısmi aktarım yapılmadı)."
                : "Durum: GERİ ALINDI (yalnız doğrulama; veritabanı değişmedi).");
        return sb.ToString();
    }
}
