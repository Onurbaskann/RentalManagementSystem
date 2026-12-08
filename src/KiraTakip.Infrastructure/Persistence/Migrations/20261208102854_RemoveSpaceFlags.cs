using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class RemoveSpaceFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Alanlar_Bayraklar",
                table: "Alanlar");

            migrationBuilder.DropColumn(
                name: "VarsayilanOnTahsis",
                table: "AlanTurleri");

            migrationBuilder.DropColumn(
                name: "OnTahsiseAcik",
                table: "Alanlar");

            migrationBuilder.DropColumn(
                name: "Paylasimli",
                table: "Alanlar");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "VarsayilanOnTahsis",
                table: "AlanTurleri",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "OnTahsiseAcik",
                table: "Alanlar",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "Paylasimli",
                table: "Alanlar",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Alanlar_Bayraklar",
                table: "Alanlar",
                sql: "(([OnTahsiseAcik] = 0 AND [Paylasimli] = 0) OR [Kullanim] = 1) AND NOT ([OnTahsiseAcik] = 1 AND [Paylasimli] = 1)");
        }
    }
}
