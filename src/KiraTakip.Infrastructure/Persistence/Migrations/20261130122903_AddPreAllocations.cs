using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class AddPreAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OnTahsisler",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AlanId = table.Column<int>(type: "int", nullable: false),
                    KiraciId = table.Column<int>(type: "int", nullable: false),
                    BaslangicTarihi = table.Column<DateTime>(type: "date", nullable: false),
                    BitisTarihi = table.Column<DateTime>(type: "date", nullable: false),
                    TahsisBitis = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Durum = table.Column<int>(type: "int", nullable: false, comment: "Active=1, Converted=2, Removed=3, Expired=4, Cancelled=5"),
                    SozlesmeId = table.Column<int>(type: "int", nullable: true),
                    DurumNedeni = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DurumTarihi = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DurumDegistiren = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    Aktif = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OnTahsisler", x => x.Id);
                    table.CheckConstraint("CK_OnTahsisler_Sira", "[BaslangicTarihi] <= [BitisTarihi]");
                    table.CheckConstraint("CK_OnTahsisler_Sozlesme", "[Durum] <> 2 OR [SozlesmeId] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_OnTahsisler_Alanlar_AlanId",
                        column: x => x.AlanId,
                        principalTable: "Alanlar",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OnTahsisler_Kiracilar_KiraciId",
                        column: x => x.KiraciId,
                        principalTable: "Kiracilar",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OnTahsisler_Sozlesmeler_SozlesmeId",
                        column: x => x.SozlesmeId,
                        principalTable: "Sozlesmeler",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OnTahsisler_Alan_Durum_Tarih",
                table: "OnTahsisler",
                columns: new[] { "AlanId", "Durum", "BaslangicTarihi", "BitisTarihi" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OnTahsisler_Kiraci_Durum",
                table: "OnTahsisler",
                columns: new[] { "KiraciId", "Durum" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OnTahsisler_SozlesmeId",
                table: "OnTahsisler",
                column: "SozlesmeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OnTahsisler");
        }
    }
}
