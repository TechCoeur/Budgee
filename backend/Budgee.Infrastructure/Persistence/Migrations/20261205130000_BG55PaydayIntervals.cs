using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG55PaydayIntervals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing income keeps its current meaning: every recorded income event was a payday.
            migrationBuilder.AddColumn<bool>(
                name: "IsPayday",
                schema: "budgee",
                table: "income_events",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPayday",
                schema: "budgee",
                table: "income_events");
        }
    }
}
