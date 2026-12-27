using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace mypetpal.Migrations
{
    /// <inheritdoc />
    public partial class AddFloorSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DecorInstances_UserId",
                table: "DecorInstances");

            migrationBuilder.AddColumn<int>(
                name: "LastFloor",
                table: "UserSettings",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "Floor",
                table: "DecorInstances",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateIndex(
                name: "IX_DecorInstances_UserId_Floor",
                table: "DecorInstances",
                columns: new[] { "UserId", "Floor" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DecorInstances_UserId_Floor",
                table: "DecorInstances");

            migrationBuilder.DropColumn(
                name: "LastFloor",
                table: "UserSettings");

            migrationBuilder.DropColumn(
                name: "Floor",
                table: "DecorInstances");

            migrationBuilder.CreateIndex(
                name: "IX_DecorInstances_UserId",
                table: "DecorInstances",
                column: "UserId");
        }
    }
}
