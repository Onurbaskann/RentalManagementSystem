using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <summary>
    /// Projede zaman tek standarttır: Türkiye iş saati. Eski kodun UTC yazdığı sütunlar iş saatine çevrilir.
    /// Eski kodun DateTime.Now ile yazdığı sütunlar zaten Türkiye saatidir (canlı sunucu UTC+3), dokunulmaz.
    /// Sözleşme işlem geçmişinde yalnız "Oluşturma" kaydı UTC yazılıyordu; o sütunda yalnız bu satırlar çevrilir.
    /// Down aynı sütunları iş saatinden UTC'ye çevirir (eski kodun standardı).
    /// </summary>
    public partial class NormalizeTimesToBusinessTime : Migration
    {
        private const string BusinessZone = "Turkey Standard Time";
        private const int CreationActivity = 1;

        private static readonly string[] AuditedTables =
        [
            "AspNetUsers", "BankaHareketleri", "Kategoriler", "Tahakkuklar", "TahakkukKalemleri", "BorcTipleri",
            "Belgeler", "BelgeTurleri", "Davetiyeler", "Sozlesmeler", "SozlesmeIslemGecmisleri", "SozlesmeAlanlari",
            "SozlesmeGruplari", "SozlesmeTarifeler", "SozlesmeIncelemeGecmisleri", "EnumDegerleri", "SanalPosIslemleri",
            "SifreSifirlamaTalepleri", "TahakkukOdemeleri", "OdemeBankaEslesmeleri", "OdemeMagazaYonlendirmeleri",
            "OnTahsisler", "GenelTarifeler", "Rezervasyonlar", "RezervasyonKatilimcilari", "RezervasyonTarifeler",
            "Roller", "Alanlar", "AlanAdresleri", "AlanOzellikTanimlari", "AlanOzellikDegerleri", "AlanTarihcesi",
            "AlanTarifeleri", "AlanTurleri", "AlanTuruVarsayilanOzellikleri", "Magazalar", "MagazaHesapBilgileri",
            "SistemAyarlari", "Kiracilar", "KullaniciYetkileri", "KullaniciYetkiKapsamlari", "KullaniciRoller"
        ];

        private static readonly (string Table, string Column)[] UtcColumns =
        [
            ("HareketGecmisleri", "CreatedAt"),
            ("SanalPosIslemOlaylari", "CreatedAt"),
            ("Belgeler", "GecersizlikTarihi"),
            ("Davetiyeler", "GecerlilikTarihi"),
            ("Davetiyeler", "KabulTarihi"),
            ("SifreSifirlamaTalepleri", "ExpiresAt"),
            ("SifreSifirlamaTalepleri", "KullanmaTarihi"),
            ("SanalPosIslemleri", "TamamlanmaTarihi"),
            ("SanalPosIslemleri", "SonSorgulamaTarihi"),
            ("SanalPosIslemleri", "OturumSonTarihi"),
            ("AlanTarihcesi", "Tarih"),
            ("MagazaHesapBilgileri", "GecerlilikBaslangici"),
            ("MagazaHesapBilgileri", "GecerlilikBitisi"),
            ("SozlesmeIncelemeGecmisleri", "IslemTarihi")
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => Convert(migrationBuilder, "UTC", BusinessZone);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => Convert(migrationBuilder, BusinessZone, "UTC");

        private static void Convert(MigrationBuilder migrationBuilder, string from, string to)
        {
            foreach (var table in AuditedTables)
                migrationBuilder.Sql(
                    $"UPDATE [{table}] SET [CreatedAt] = {Shift("[CreatedAt]", from, to)}, [UpdatedAt] = {Shift("[UpdatedAt]", from, to)};");

            foreach (var (table, column) in UtcColumns)
                migrationBuilder.Sql($"UPDATE [{table}] SET [{column}] = {Shift($"[{column}]", from, to)};");

            migrationBuilder.Sql(
                $"UPDATE [SozlesmeIslemGecmisleri] SET [IslemTarihi] = {Shift("[IslemTarihi]", from, to)} WHERE [IslemTipi] = {CreationActivity};");
        }

        private static string Shift(string column, string from, string to)
            => $"CONVERT(datetime2, ({column} AT TIME ZONE '{from}') AT TIME ZONE '{to}')";
    }
}
