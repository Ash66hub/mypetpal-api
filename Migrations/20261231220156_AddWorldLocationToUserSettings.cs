using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace mypetpal.Migrations
{
    /// <inheritdoc />
    public partial class AddWorldLocationToUserSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LastLocation",
                table: "UserSettings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "house");

            migrationBuilder.AddColumn<float>(
                name: "LastWorldX",
                table: "UserSettings",
                type: "real",
                nullable: false,
                defaultValue: 0f);

            migrationBuilder.AddColumn<float>(
                name: "LastWorldY",
                table: "UserSettings",
                type: "real",
                nullable: false,
                defaultValue: 0f);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastLocation",
                table: "UserSettings");

            migrationBuilder.DropColumn(
                name: "LastWorldX",
                table: "UserSettings");

            migrationBuilder.DropColumn(
                name: "LastWorldY",
                table: "UserSettings");
        }
    }
}
