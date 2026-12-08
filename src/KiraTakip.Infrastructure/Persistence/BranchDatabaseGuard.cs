using Microsoft.Data.SqlClient;

namespace KiraTakip.Data;

// alan-hiyerarsisi dalı geliştirmede yalnız DBTeknoPark_Test ile çalışır. main'e birleşirken kaldırılır (spec S-14, F6).
// Canlı DBTeknoPark yalnız deploy edilmiş uygulamanın (Development dışı ortam) açılışında kabul edilir;
// EF araçları (migration) ve Excel aktarımı canlıya bağlanamaz.
public static class BranchDatabaseGuard
{
    public const string TestDatabaseName = "DBTeknoPark_Test";
    public const string LiveDatabaseName = "DBTeknoPark";

    public static void EnsureDevelopmentDatabase(string? connectionString)
        => EnsureOneOf(connectionString, [TestDatabaseName]);

    public static void EnsureApplicationDatabase(string? connectionString, bool isDevelopment)
        => EnsureOneOf(connectionString, isDevelopment ? [TestDatabaseName] : [TestDatabaseName, LiveDatabaseName]);

    private static void EnsureOneOf(string? connectionString, string[] allowedDatabaseNames)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Bağlantı dizesi boş; alan-hiyerarsisi dalında veritabanı doğrulanamadı.");

        string databaseName;
        try
        {
            databaseName = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("Bağlantı dizesi çözümlenemedi; alan-hiyerarsisi dalında veritabanı doğrulanamadı.");
        }

        if (!allowedDatabaseNames.Contains(databaseName, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"alan-hiyerarsisi dalı burada yalnız {string.Join(" / ", allowedDatabaseNames)} veritabanıyla çalışır. Yapılandırılan veritabanı: {databaseName}");
    }
}
