using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace mypetpal.Migrations
{
    /// <inheritdoc />
    public partial class AddExperienceWindowToMiniGameScores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExperienceEarnedInWindow",
                table: "MiniGameScores",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExperienceWindowStartUtc",
                table: "MiniGameScores",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExperienceEarnedInWindow",
                table: "MiniGameScores");

            migrationBuilder.DropColumn(
                name: "ExperienceWindowStartUtc",
                table: "MiniGameScores");
        }
    }
}
