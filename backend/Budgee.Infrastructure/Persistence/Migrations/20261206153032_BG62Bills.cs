using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG62Bills : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsBill",
                schema: "budgee",
                table: "obligations",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsBill",
                schema: "budgee",
                table: "obligations");
        }
    }
}
