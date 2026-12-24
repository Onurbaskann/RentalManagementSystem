using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class AddAnchoredMonthlyPeriodsSetting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM SistemAyarlari WHERE Anahtar = N'Lease.AnchoredMonthlyPeriods' AND IsDeleted = 0)
    INSERT INTO SistemAyarlari (CreatedAt, CreatedBy, Aktif, IsDeleted, Anahtar, UpdatedAt, UpdatedBy, Deger)
    VALUES (CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'Turkey Standard Time' AS datetime2), N'System', 1, 0,
            N'Lease.AnchoredMonthlyPeriods', NULL, NULL, N'false');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Ayar satırı bilinçli olarak silinmez.
        }
    }
}
