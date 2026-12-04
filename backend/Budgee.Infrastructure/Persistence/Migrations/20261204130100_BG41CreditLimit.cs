using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG41CreditLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "card_guardrails",
                schema: "budgee",
                table: "cards");

            migrationBuilder.AddColumn<long>(
                name: "CreditLimitMinor",
                schema: "budgee",
                table: "cards",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "card_guardrails",
                schema: "budgee",
                table: "cards",
                sql: "\"CapMinor\" > 0 AND (\"CreditLimitMinor\" IS NULL OR \"CreditLimitMinor\" > 0) AND \"WarningPercent\" BETWEEN 1 AND 99 AND (\"CutoffDay\" IS NULL OR \"CutoffDay\" BETWEEN 1 AND 31) AND (\"DueDay\" IS NULL OR \"DueDay\" BETWEEN 1 AND 31)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "card_guardrails",
                schema: "budgee",
                table: "cards");

            migrationBuilder.DropColumn(
                name: "CreditLimitMinor",
                schema: "budgee",
                table: "cards");

            migrationBuilder.AddCheckConstraint(
                name: "card_guardrails",
                schema: "budgee",
                table: "cards",
                sql: "\"CapMinor\" > 0 AND \"WarningPercent\" BETWEEN 1 AND 99 AND (\"CutoffDay\" IS NULL OR \"CutoffDay\" BETWEEN 1 AND 31) AND (\"DueDay\" IS NULL OR \"DueDay\" BETWEEN 1 AND 31)");
        }
    }
}
