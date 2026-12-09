using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class BilledAreaChangedComment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "IslemTipi",
                table: "SozlesmeIncelemeGecmisleri",
                type: "int",
                nullable: false,
                comment: "DraftCreated=1, DraftUpdated=2, RevisionRequested=3, Resubmitted=4, Approved=5, Deleted=6, BilledAreaChanged=7",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "DraftCreated=1, DraftUpdated=2, RevisionRequested=3, Resubmitted=4, Approved=5, Deleted=6");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "IslemTipi",
                table: "SozlesmeIncelemeGecmisleri",
                type: "int",
                nullable: false,
                comment: "DraftCreated=1, DraftUpdated=2, RevisionRequested=3, Resubmitted=4, Approved=5, Deleted=6",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "DraftCreated=1, DraftUpdated=2, RevisionRequested=3, Resubmitted=4, Approved=5, Deleted=6, BilledAreaChanged=7");
        }
    }
}
