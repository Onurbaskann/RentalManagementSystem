using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class AddOnlinePaymentEnabledSetting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "MagazaHesapBilgisiId",
                table: "TahakkukOdemeleri",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM SistemAyarlari WHERE Anahtar = N'Payment.OnlinePaymentEnabled' AND IsDeleted = 0)
    INSERT INTO SistemAyarlari (CreatedAt, CreatedBy, Aktif, IsDeleted, Anahtar, UpdatedAt, UpdatedBy, Deger)
    VALUES (CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'Turkey Standard Time' AS datetime2), N'System', 1, 0,
            N'Payment.OnlinePaymentEnabled', NULL, NULL, N'true');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Ayar satırı bilinçli olarak silinmez; mağazasız ödeme varsa kolon geri alınamaz.
            migrationBuilder.AlterColumn<int>(
                name: "MagazaHesapBilgisiId",
                table: "TahakkukOdemeleri",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
