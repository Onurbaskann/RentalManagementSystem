using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class ReplaceDueDateRuleWithPaymentGrace : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "OdemeEkSuresiGun",
                table: "Sozlesmeler",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Eski vade kuralı: her ayın X'i de dönemin X. günü de ek süre N = X - 1 olur (0-30 ile sınırlı).
            // Tahakkuklar.VadeTarihi değerlerine dokunulmaz.
            migrationBuilder.Sql(
                "EXEC(N'UPDATE [Sozlesmeler] SET [OdemeEkSuresiGun] = CASE WHEN [VadeGunu] - 1 > 30 THEN 30 WHEN [VadeGunu] < 1 THEN 0 ELSE [VadeGunu] - 1 END')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sozlesmeler_OdemeEkSuresiGun",
                table: "Sozlesmeler",
                sql: "[OdemeEkSuresiGun] BETWEEN 0 AND 30");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sozlesmeler_VadeGunu",
                table: "Sozlesmeler");

            migrationBuilder.DropColumn(
                name: "VadeGunu",
                table: "Sozlesmeler");

            migrationBuilder.DropColumn(
                name: "VadeKuraliTipi",
                table: "Sozlesmeler");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "VadeKuraliTipi",
                table: "Sozlesmeler",
                type: "int",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<int>(
                name: "VadeGunu",
                table: "Sozlesmeler",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql(
                "EXEC(N'UPDATE [Sozlesmeler] SET [VadeKuraliTipi] = 2, [VadeGunu] = [OdemeEkSuresiGun] + 1')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sozlesmeler_VadeGunu",
                table: "Sozlesmeler",
                sql: "[VadeGunu] BETWEEN 1 AND 31");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sozlesmeler_OdemeEkSuresiGun",
                table: "Sozlesmeler");

            migrationBuilder.DropColumn(
                name: "OdemeEkSuresiGun",
                table: "Sozlesmeler");
        }
    }
}
