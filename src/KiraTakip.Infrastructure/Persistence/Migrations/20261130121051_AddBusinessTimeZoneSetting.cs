using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class AddBusinessTimeZoneSetting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM SistemAyarlari WHERE Anahtar = N'General.BusinessTimeZoneId' AND IsDeleted = 0)
    INSERT INTO SistemAyarlari (CreatedAt, CreatedBy, Aktif, IsDeleted, Anahtar, UpdatedAt, UpdatedBy, Deger)
    VALUES (SYSUTCDATETIME(), N'System', 1, 0, N'General.BusinessTimeZoneId', NULL, NULL, N'Europe/Istanbul');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Up yalnız eksikse ekler; önceden var olan ayarı geri almada silmemek için Down bilinçli olarak boştur.
        }
    }
}
