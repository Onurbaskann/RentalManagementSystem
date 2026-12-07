using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <inheritdoc />
    public partial class SpaceHistoryChildDeleted : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "Alan",
                table: "AlanTarihcesi",
                type: "int",
                nullable: false,
                comment: "Created=1, Type=2, Name=3, Parent=4, Area=5, Usage=6, PreAllocatable=7, Shared=8, Active=9, ChildDeleted=10",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "Created=1, Type=2, Name=3, Parent=4, Area=5, Usage=6, PreAllocatable=7, Shared=8, Active=9");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "Alan",
                table: "AlanTarihcesi",
                type: "int",
                nullable: false,
                comment: "Created=1, Type=2, Name=3, Parent=4, Area=5, Usage=6, PreAllocatable=7, Shared=8, Active=9",
                oldClrType: typeof(int),
                oldType: "int",
                oldComment: "Created=1, Type=2, Name=3, Parent=4, Area=5, Usage=6, PreAllocatable=7, Shared=8, Active=9, ChildDeleted=10");
        }
    }
}
