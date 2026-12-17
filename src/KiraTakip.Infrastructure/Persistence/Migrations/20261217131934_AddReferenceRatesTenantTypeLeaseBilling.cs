using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class AddReferenceRatesTenantTypeLeaseBilling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FaturalamaDonemi",
                table: "Sozlesmeler",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "Monthly=1, Quarterly=3, Yearly=12");

            migrationBuilder.AddColumn<decimal>(
                name: "KesinTeminatTutari",
                table: "Sozlesmeler",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TufeArtisiAcikMi",
                table: "Sozlesmeler",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "KiraciTuru",
                table: "Kiracilar",
                type: "int",
                nullable: false,
                defaultValue: 1,
                comment: "Tuzel=1, Gercek=2");

            migrationBuilder.CreateTable(
                name: "Oranlar",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OranTuru = table.Column<int>(type: "int", nullable: false, comment: "Kdv=1, TufeOrtalama12=2"),
                    Yil = table.Column<int>(type: "int", nullable: true, comment: "TÜFE oranının yılı; KDV için boş."),
                    Ay = table.Column<int>(type: "int", nullable: true, comment: "TÜFE oranının ayı (1-12); KDV için boş."),
                    Deger = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false, comment: "Oran değeri; KDV için yüzde (0-100)."),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    Aktif = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Oranlar", x => x.Id);
                    table.CheckConstraint("CK_Oranlar_Kdv", "[OranTuru] <> 1 OR ([Yil] IS NULL AND [Ay] IS NULL AND [Deger] >= 0 AND [Deger] <= 100)");
                    table.CheckConstraint("CK_Oranlar_Tufe", "[OranTuru] <> 2 OR ([Yil] IS NOT NULL AND [Ay] IS NOT NULL AND [Ay] >= 1 AND [Ay] <= 12)");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sozlesmeler_FaturalamaDonemi",
                table: "Sozlesmeler",
                sql: "[FaturalamaDonemi] IN (1,3,12)");

            migrationBuilder.CreateIndex(
                name: "UX_Oranlar_Kdv",
                table: "Oranlar",
                column: "OranTuru",
                unique: true,
                filter: "[OranTuru] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Oranlar_Tur_Yil_Ay",
                table: "Oranlar",
                columns: new[] { "OranTuru", "Yil", "Ay" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM Oranlar WHERE OranTuru = 1 AND IsDeleted = 0)
    INSERT INTO Oranlar (OranTuru, Yil, Ay, Deger, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, Aktif)
    VALUES (1, NULL, NULL, 20, CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'Turkey Standard Time' AS datetime2), N'System', NULL, NULL, 0, 1);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Oranlar");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sozlesmeler_FaturalamaDonemi",
                table: "Sozlesmeler");

            migrationBuilder.DropColumn(
                name: "FaturalamaDonemi",
                table: "Sozlesmeler");

            migrationBuilder.DropColumn(
                name: "KesinTeminatTutari",
                table: "Sozlesmeler");

            migrationBuilder.DropColumn(
                name: "TufeArtisiAcikMi",
                table: "Sozlesmeler");

            migrationBuilder.DropColumn(
                name: "KiraciTuru",
                table: "Kiracilar");
        }
    }
}
