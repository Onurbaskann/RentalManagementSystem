using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Data;

// Yapılandırılan kurum kodu ile veritabanı damgası uyuşmadan uygulama/araç yazmaya başlamaz. Yalnız okur.
public static class InstitutionStampGuard
{
    public static async Task EnsureAsync(ApplicationDbContext db, string? configuredCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(configuredCode))
            throw new InvalidOperationException("Institution:Code boş; veritabanının kurum damgası doğrulanamadı.");

        var stampedCode = await db.InstitutionStamps.AsNoTracking()
            .Select(stamp => stamp.InstitutionCode)
            .SingleOrDefaultAsync(ct);

        if (stampedCode is null)
            throw new InvalidOperationException(
                $"Veritabanında kurum damgası (KurumDamgasi) yok. Beklenen kurum kodu: {configuredCode}");

        if (!string.Equals(stampedCode, configuredCode, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"Veritabanı başka bir kuruma ait. Damgadaki kod: {stampedCode}, beklenen kod: {configuredCode}");
    }
}
