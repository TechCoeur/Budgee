using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG63DebtEndOfTerm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EndFeeLabel",
                schema: "budgee",
                table: "debts",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "EndFeeMinor",
                schema: "budgee",
                table: "debts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EndFeeReplacesLast",
                schema: "budgee",
                table: "debts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EndsOn",
                schema: "budgee",
                table: "debts",
                type: "date",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "debt_end_of_term",
                schema: "budgee",
                table: "debts",
                sql: "\"EndFeeMinor\" IS NULL OR (\"EndFeeMinor\" > 0 AND \"EndsOn\" IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "debt_end_of_term",
                schema: "budgee",
                table: "debts");

            migrationBuilder.DropColumn(
                name: "EndFeeLabel",
                schema: "budgee",
                table: "debts");

            migrationBuilder.DropColumn(
                name: "EndFeeMinor",
                schema: "budgee",
                table: "debts");

            migrationBuilder.DropColumn(
                name: "EndFeeReplacesLast",
                schema: "budgee",
                table: "debts");

            migrationBuilder.DropColumn(
                name: "EndsOn",
                schema: "budgee",
                table: "debts");
        }
    }
}
