using Microsoft.Data.SqlClient;

namespace KiraTakip.Data;

// alan-hiyerarsisi dalı yalnız DBTeknoPark_Test (test) ve DBTeknoPark (canlı) ile çalışır. main'e birleşirken kaldırılır (spec S-14, F6).
public static class BranchDatabaseGuard
{
    public const string TestDatabaseName = "DBTeknoPark_Test";
    public const string LiveDatabaseName = "DBTeknoPark";
    private static readonly string[] AllowedDatabaseNames = [TestDatabaseName, LiveDatabaseName];

    public static void EnsureAllowed(string? connectionString)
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

        if (!AllowedDatabaseNames.Contains(databaseName, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"alan-hiyerarsisi dalı yalnız {string.Join(" / ", AllowedDatabaseNames)} veritabanıyla çalışır. Yapılandırılan veritabanı: {databaseName}");
    }
}
