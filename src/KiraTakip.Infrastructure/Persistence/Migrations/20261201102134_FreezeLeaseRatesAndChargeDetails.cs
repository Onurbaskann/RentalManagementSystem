using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class FreezeLeaseRatesAndChargeDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Tahakkuklar_SozlesmeDonem_TekTahakkuk",
                table: "Tahakkuklar");

            migrationBuilder.DropIndex(
                name: "UX_SozlesmeTarifeler_SozlesmeBorc",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SozlesmeTarifeler_Degerler",
                table: "SozlesmeTarifeler");

            migrationBuilder.AddColumn<int>(
                name: "DegistirilenTahakkukId",
                table: "Tahakkuklar",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "YenidenUretimleIptal",
                table: "Tahakkuklar",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<int>(
                name: "HesaplamaYontemi",
                table: "TahakkukKalemleri",
                type: "int",
                nullable: true,
                comment: "Fixed=1, M2=2",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "Fixed=1, M2=2");

            migrationBuilder.AlterColumn<decimal>(
                name: "Carpan",
                table: "TahakkukKalemleri",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "BirimDegeri",
                table: "TahakkukKalemleri",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "KdvOrani",
                table: "SozlesmeTarifeler",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(5,2)",
                oldPrecision: 5,
                oldScale: 2);

            migrationBuilder.AlterColumn<int>(
                name: "HesaplamaYontemi",
                table: "SozlesmeTarifeler",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<decimal>(
                name: "BirimDeger",
                table: "SozlesmeTarifeler",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4);

            migrationBuilder.AddColumn<DateTime>(
                name: "DondurmaTarihi",
                table: "SozlesmeTarifeler",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GecerlilikBaslangici",
                table: "SozlesmeTarifeler",
                type: "date",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<int>(
                name: "KaynakAlanId",
                table: "SozlesmeTarifeler",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "KaynakAlanTarifeId",
                table: "SozlesmeTarifeler",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "KaynakGenelTarifeId",
                table: "SozlesmeTarifeler",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "KaynakTipi",
                table: "SozlesmeTarifeler",
                type: "int",
                nullable: false,
                defaultValue: 0,
                comment: "LeaseSpecific=1, SpaceRate=2, GeneralRate=3, NotCharged=4");

            migrationBuilder.AddColumn<int>(
                name: "KiraciKategoriId",
                table: "SozlesmeTarifeler",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SozlesmeAlanId",
                table: "SozlesmeTarifeler",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "TahakkukKalemDetaylari",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TahakkukKalemId = table.Column<int>(type: "int", nullable: false),
                    SozlesmeAlanId = table.Column<int>(type: "int", nullable: false),
                    SozlesmeTarifeId = table.Column<int>(type: "int", nullable: true),
                    HesaplamaYontemi = table.Column<int>(type: "int", nullable: false, comment: "Fixed=1, M2=2"),
                    BirimDeger = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Carpan = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    KdvOrani = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    Tutar = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    KdvTutari = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    Aktif = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TahakkukKalemDetaylari", x => x.Id);
                    table.CheckConstraint("CK_TahakkukKalemDetaylari_KdvOrani", "[KdvOrani] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_TahakkukKalemDetaylari_Tutarlar_Pozitif", "[Tutar] >= 0 AND [KdvTutari] >= 0");
                    table.ForeignKey(
                        name: "FK_TahakkukKalemDetaylari_SozlesmeAlanlari_SozlesmeAlanId",
                        column: x => x.SozlesmeAlanId,
                        principalTable: "SozlesmeAlanlari",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TahakkukKalemDetaylari_SozlesmeTarifeler_SozlesmeTarifeId",
                        column: x => x.SozlesmeTarifeId,
                        principalTable: "SozlesmeTarifeler",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TahakkukKalemDetaylari_TahakkukKalemleri_TahakkukKalemId",
                        column: x => x.TahakkukKalemId,
                        principalTable: "TahakkukKalemleri",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "UX_Tahakkuklar_DegistirilenTahakkukId",
                table: "Tahakkuklar",
                column: "DegistirilenTahakkukId",
                unique: true,
                filter: "[DegistirilenTahakkukId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Tahakkuklar_SozlesmeDonem_TekTahakkuk",
                table: "Tahakkuklar",
                columns: new[] { "SozlesmeId", "DonemBaslangici" },
                unique: true,
                filter: "[SozlesmeId] IS NOT NULL AND [KaynakTipi] = 1 AND [IsDeleted] = 0 AND [YenidenUretimleIptal] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_TahakkukKalemleri_TahakkukTipKdv",
                table: "TahakkukKalemleri",
                columns: new[] { "TahakkukId", "TahakkukTipiId", "KdvOrani" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_SozlesmeTarifeler_KaynakAlanId",
                table: "SozlesmeTarifeler",
                column: "KaynakAlanId");

            migrationBuilder.CreateIndex(
                name: "IX_SozlesmeTarifeler_KaynakAlanTarifeId",
                table: "SozlesmeTarifeler",
                column: "KaynakAlanTarifeId");

            migrationBuilder.CreateIndex(
                name: "IX_SozlesmeTarifeler_KaynakGenelTarifeId",
                table: "SozlesmeTarifeler",
                column: "KaynakGenelTarifeId");

            migrationBuilder.CreateIndex(
                name: "IX_SozlesmeTarifeler_KiraciKategoriId",
                table: "SozlesmeTarifeler",
                column: "KiraciKategoriId");

            migrationBuilder.CreateIndex(
                name: "IX_SozlesmeTarifeler_SozlesmeId",
                table: "SozlesmeTarifeler",
                column: "SozlesmeId");

            migrationBuilder.CreateIndex(
                name: "UX_SozlesmeTarifeler_AlanBorcGecerlilik",
                table: "SozlesmeTarifeler",
                columns: new[] { "SozlesmeAlanId", "BorcTipiId", "GecerlilikBaslangici" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SozlesmeTarifeler_Degerler",
                table: "SozlesmeTarifeler",
                sql: "([BirimDeger] IS NULL OR [BirimDeger] >= 0) AND ([KdvOrani] IS NULL OR [KdvOrani] BETWEEN 0 AND 100)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SozlesmeTarifeler_GecerlilikAyBasi",
                table: "SozlesmeTarifeler",
                sql: "DAY([GecerlilikBaslangici]) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SozlesmeTarifeler_Kaynak",
                table: "SozlesmeTarifeler",
                sql: "([KaynakTipi] = 1 AND [KaynakAlanId] IS NULL AND [KaynakAlanTarifeId] IS NULL AND [KaynakGenelTarifeId] IS NULL AND [HesaplamaYontemi] IS NOT NULL AND [BirimDeger] IS NOT NULL AND [KdvOrani] IS NOT NULL) OR ([KaynakTipi] = 2 AND [KaynakAlanId] IS NOT NULL AND [KaynakAlanTarifeId] IS NOT NULL AND [KaynakGenelTarifeId] IS NULL AND [HesaplamaYontemi] IS NOT NULL AND [BirimDeger] IS NOT NULL AND [KdvOrani] IS NOT NULL) OR ([KaynakTipi] = 3 AND [KaynakGenelTarifeId] IS NOT NULL AND [KaynakAlanId] IS NULL AND [KaynakAlanTarifeId] IS NULL AND [HesaplamaYontemi] IS NOT NULL AND [BirimDeger] IS NOT NULL AND [KdvOrani] IS NOT NULL) OR ([KaynakTipi] = 4 AND [HesaplamaYontemi] IS NULL AND [BirimDeger] IS NULL AND [KdvOrani] IS NULL AND [KaynakAlanId] IS NULL AND [KaynakAlanTarifeId] IS NULL AND [KaynakGenelTarifeId] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_TahakkukKalemDetaylari_SozlesmeAlanId",
                table: "TahakkukKalemDetaylari",
                column: "SozlesmeAlanId");

            migrationBuilder.CreateIndex(
                name: "IX_TahakkukKalemDetaylari_SozlesmeTarifeId",
                table: "TahakkukKalemDetaylari",
                column: "SozlesmeTarifeId");

            migrationBuilder.CreateIndex(
                name: "UX_TahakkukKalemDetaylari_KalemAlan",
                table: "TahakkukKalemDetaylari",
                columns: new[] { "TahakkukKalemId", "SozlesmeAlanId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.AddForeignKey(
                name: "FK_SozlesmeTarifeler_AlanTarifeleri_KaynakAlanTarifeId",
                table: "SozlesmeTarifeler",
                column: "KaynakAlanTarifeId",
                principalTable: "AlanTarifeleri",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SozlesmeTarifeler_Alanlar_KaynakAlanId",
                table: "SozlesmeTarifeler",
                column: "KaynakAlanId",
                principalTable: "Alanlar",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SozlesmeTarifeler_GenelTarifeler_KaynakGenelTarifeId",
                table: "SozlesmeTarifeler",
                column: "KaynakGenelTarifeId",
                principalTable: "GenelTarifeler",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SozlesmeTarifeler_Kategoriler_KiraciKategoriId",
                table: "SozlesmeTarifeler",
                column: "KiraciKategoriId",
                principalTable: "Kategoriler",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SozlesmeTarifeler_SozlesmeAlanlari_SozlesmeAlanId",
                table: "SozlesmeTarifeler",
                column: "SozlesmeAlanId",
                principalTable: "SozlesmeAlanlari",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Tahakkuklar_Tahakkuklar_DegistirilenTahakkukId",
                table: "Tahakkuklar",
                column: "DegistirilenTahakkukId",
                principalTable: "Tahakkuklar",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SozlesmeTarifeler_AlanTarifeleri_KaynakAlanTarifeId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropForeignKey(
                name: "FK_SozlesmeTarifeler_Alanlar_KaynakAlanId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropForeignKey(
                name: "FK_SozlesmeTarifeler_GenelTarifeler_KaynakGenelTarifeId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropForeignKey(
                name: "FK_SozlesmeTarifeler_Kategoriler_KiraciKategoriId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropForeignKey(
                name: "FK_SozlesmeTarifeler_SozlesmeAlanlari_SozlesmeAlanId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropForeignKey(
                name: "FK_Tahakkuklar_Tahakkuklar_DegistirilenTahakkukId",
                table: "Tahakkuklar");

            migrationBuilder.DropTable(
                name: "TahakkukKalemDetaylari");

            migrationBuilder.DropIndex(
                name: "UX_Tahakkuklar_DegistirilenTahakkukId",
                table: "Tahakkuklar");

            migrationBuilder.DropIndex(
                name: "UX_Tahakkuklar_SozlesmeDonem_TekTahakkuk",
                table: "Tahakkuklar");

            migrationBuilder.DropIndex(
                name: "UX_TahakkukKalemleri_TahakkukTipKdv",
                table: "TahakkukKalemleri");

            migrationBuilder.DropIndex(
                name: "IX_SozlesmeTarifeler_KaynakAlanId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropIndex(
                name: "IX_SozlesmeTarifeler_KaynakAlanTarifeId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropIndex(
                name: "IX_SozlesmeTarifeler_KaynakGenelTarifeId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropIndex(
                name: "IX_SozlesmeTarifeler_KiraciKategoriId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropIndex(
                name: "IX_SozlesmeTarifeler_SozlesmeId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropIndex(
                name: "UX_SozlesmeTarifeler_AlanBorcGecerlilik",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SozlesmeTarifeler_Degerler",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SozlesmeTarifeler_GecerlilikAyBasi",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SozlesmeTarifeler_Kaynak",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropColumn(
                name: "DegistirilenTahakkukId",
                table: "Tahakkuklar");

            migrationBuilder.DropColumn(
                name: "YenidenUretimleIptal",
                table: "Tahakkuklar");

            migrationBuilder.DropColumn(
                name: "DondurmaTarihi",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropColumn(
                name: "GecerlilikBaslangici",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropColumn(
                name: "KaynakAlanId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropColumn(
                name: "KaynakAlanTarifeId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropColumn(
                name: "KaynakGenelTarifeId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropColumn(
                name: "KaynakTipi",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropColumn(
                name: "KiraciKategoriId",
                table: "SozlesmeTarifeler");

            migrationBuilder.DropColumn(
                name: "SozlesmeAlanId",
                table: "SozlesmeTarifeler");

            migrationBuilder.AlterColumn<int>(
                name: "HesaplamaYontemi",
                table: "TahakkukKalemleri",
                type: "int",
                nullable: false,
                defaultValue: 0,
                comment: "Fixed=1, M2=2",
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true,
                oldComment: "Fixed=1, M2=2");

            migrationBuilder.AlterColumn<decimal>(
                name: "Carpan",
                table: "TahakkukKalemleri",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "BirimDegeri",
                table: "TahakkukKalemleri",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "KdvOrani",
                table: "SozlesmeTarifeler",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(5,2)",
                oldPrecision: 5,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "HesaplamaYontemi",
                table: "SozlesmeTarifeler",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "BirimDeger",
                table: "SozlesmeTarifeler",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_Tahakkuklar_SozlesmeDonem_TekTahakkuk",
                table: "Tahakkuklar",
                columns: new[] { "SozlesmeId", "DonemBaslangici" },
                unique: true,
                filter: "[SozlesmeId] IS NOT NULL AND [KaynakTipi] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_SozlesmeTarifeler_SozlesmeBorc",
                table: "SozlesmeTarifeler",
                columns: new[] { "SozlesmeId", "BorcTipiId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SozlesmeTarifeler_Degerler",
                table: "SozlesmeTarifeler",
                sql: "[BirimDeger] >= 0 AND [KdvOrani] BETWEEN 0 AND 100");
        }
    }
}
