using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class RemoveMinimumUsageAreaSetting : Migration
    {
        /// <inheritdoc />
        // S1 (D17): ayar kontenjanla birlikte kaldırıldı; AddSharedAndCapacityUnits'in eklediği satır yetim kalıyordu.
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM SistemAyarlari WHERE Anahtar = N'Lease.MinimumUsageArea';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "SistemAyarlari",
                columns: new[]
                {
                    "Id", "CreatedAt", "CreatedBy", "Aktif", "IsDeleted",
                    "Anahtar", "UpdatedAt", "UpdatedBy", "Deger"
                },
                values: new object[]
                {
                    17, new DateTime(2026, 11, 17, 0, 0, 0, DateTimeKind.Utc),
                    "System", true, false, "Lease.MinimumUsageArea", null, null, "5"
                });
        }
    }
}
