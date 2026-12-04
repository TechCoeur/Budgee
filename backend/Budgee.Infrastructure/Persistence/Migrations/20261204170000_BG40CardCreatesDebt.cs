using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG40CardCreatesDebt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(name: "debt_amounts", schema: "budgee", table: "debts");
            migrationBuilder.AddCheckConstraint(name: "debt_amounts", schema: "budgee", table: "debts",
                sql: "\"BalanceMinor\" >= 0 AND (\"MinimumMinor\" > 0 OR \"Type\" = 'CreditCard' AND \"MinimumMinor\" = 0) AND (\"AnnualRateBps\" IS NULL OR \"AnnualRateBps\" >= 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(name: "debt_amounts", schema: "budgee", table: "debts");
            migrationBuilder.AddCheckConstraint(name: "debt_amounts", schema: "budgee", table: "debts",
                sql: "\"BalanceMinor\" >= 0 AND \"MinimumMinor\" > 0 AND (\"AnnualRateBps\" IS NULL OR \"AnnualRateBps\" >= 0)");
        }
    }
}
