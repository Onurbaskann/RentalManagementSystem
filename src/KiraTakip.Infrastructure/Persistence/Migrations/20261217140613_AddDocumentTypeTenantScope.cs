using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentTypeTenantScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "UygulanacakKiraciTuru",
                table: "BelgeTurleri",
                type: "int",
                nullable: false,
                defaultValue: 0,
                comment: "Hepsi=0, Tuzel=1, Gercek=2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UygulanacakKiraciTuru",
                table: "BelgeTurleri");
        }
    }
}
