using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FinancialRecordsRelease1 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "wallet_amounts",
                schema: "budgee",
                table: "wallets");

            migrationBuilder.DropCheckConstraint(
                name: "debt_amounts",
                schema: "budgee",
                table: "debts");

            migrationBuilder.AddColumn<DateOnly>(
                name: "ActualOn",
                schema: "budgee",
                table: "payments",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<bool>(
                name: "AllocationUnknown",
                schema: "budgee",
                table: "payments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "FeesMinor",
                schema: "budgee",
                table: "payments",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "InterestMinor",
                schema: "budgee",
                table: "payments",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PrincipalMinor",
                schema: "budgee",
                table: "payments",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                schema: "budgee",
                table: "payments",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Category",
                schema: "budgee",
                table: "obligations",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "Other");

            migrationBuilder.AddColumn<bool>(
                name: "IsCancelled",
                schema: "budgee",
                table: "obligations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsVariable",
                schema: "budgee",
                table: "obligations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "OriginalEstimateMinor",
                schema: "budgee",
                table: "obligations",
                type: "bigint",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "AnnualRateBps",
                schema: "budgee",
                table: "debts",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "Frequency",
                schema: "budgee",
                table: "debts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "NextDueOn",
                schema: "budgee",
                table: "debts",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<string>(
                name: "Type",
                schema: "budgee",
                table: "debts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "Other");

            migrationBuilder.CreateTable(
                name: "debt_balance_corrections",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DebtId = table.Column<Guid>(type: "uuid", nullable: false),
                    PreviousBalanceMinor = table.Column<long>(type: "bigint", nullable: false),
                    NewBalanceMinor = table.Column<long>(type: "bigint", nullable: false),
                    Reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_debt_balance_corrections", x => x.Id);
                    table.UniqueConstraint("AK_debt_balance_corrections_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("debt_balance_correction_amounts", "\"PreviousBalanceMinor\" >= 0 AND \"NewBalanceMinor\" >= 0");
                    table.ForeignKey(
                        name: "FK_debt_balance_corrections_debts_UserId_DebtId",
                        columns: x => new { x.UserId, x.DebtId },
                        principalSchema: "budgee",
                        principalTable: "debts",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_corrections",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginalPaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    PrincipalMinor = table.Column<long>(type: "bigint", nullable: true),
                    Reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_corrections", x => x.Id);
                    table.UniqueConstraint("AK_payment_corrections_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("payment_correction_amounts", "\"AmountMinor\" > 0 AND (\"PrincipalMinor\" IS NULL OR (\"PrincipalMinor\" >= 0 AND \"PrincipalMinor\" <= \"AmountMinor\"))");
                    table.ForeignKey(
                        name: "FK_payment_corrections_payments_UserId_OriginalPaymentId",
                        columns: x => new { x.UserId, x.OriginalPaymentId },
                        principalSchema: "budgee",
                        principalTable: "payments",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "wallet_amounts",
                schema: "budgee",
                table: "wallets",
                sql: "\"AvailableMinor\" >= -1000000000000 AND \"AvailableMinor\" <= 1000000000000 AND \"BufferMinor\" >= 0 AND \"PlannedSavingsMinor\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "payment_allocation",
                schema: "budgee",
                table: "payments",
                sql: "(\"PrincipalMinor\" IS NULL OR \"PrincipalMinor\" >= 0) AND (\"InterestMinor\" IS NULL OR \"InterestMinor\" >= 0) AND (\"FeesMinor\" IS NULL OR \"FeesMinor\" >= 0)");

            migrationBuilder.AddCheckConstraint(
                name: "debt_amounts",
                schema: "budgee",
                table: "debts",
                sql: "\"BalanceMinor\" >= 0 AND \"MinimumMinor\" > 0 AND (\"AnnualRateBps\" IS NULL OR \"AnnualRateBps\" >= 0)");

            migrationBuilder.CreateIndex(
                name: "IX_debt_balance_corrections_UserId",
                schema: "budgee",
                table: "debt_balance_corrections",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_debt_balance_corrections_UserId_DebtId",
                schema: "budgee",
                table: "debt_balance_corrections",
                columns: new[] { "UserId", "DebtId" });

            migrationBuilder.CreateIndex(
                name: "IX_payment_corrections_UserId",
                schema: "budgee",
                table: "payment_corrections",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_payment_corrections_UserId_OriginalPaymentId",
                schema: "budgee",
                table: "payment_corrections",
                columns: new[] { "UserId", "OriginalPaymentId" });

            // Existing records predate these fields. Backfill as the table owner, then
            // restore FORCE RLS before any application role can access them.
            migrationBuilder.Sql("ALTER TABLE budgee.payments NO FORCE ROW LEVEL SECURITY; ALTER TABLE budgee.debts NO FORCE ROW LEVEL SECURITY; ALTER TABLE budgee.obligations NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("UPDATE budgee.payments SET \"ActualOn\" = (\"ConfirmedAt\" AT TIME ZONE 'Asia/Manila')::date WHERE \"ActualOn\" = '-infinity'::date;");
            migrationBuilder.Sql("UPDATE budgee.debts d SET \"NextDueOn\" = (SELECT min(o.\"DueOn\") FROM budgee.obligations o WHERE o.\"UserId\" = d.\"UserId\" AND o.\"DebtId\" = d.\"Id\") WHERE \"NextDueOn\" = '-infinity'::date;");
            migrationBuilder.Sql("ALTER TABLE budgee.payments FORCE ROW LEVEL SECURITY; ALTER TABLE budgee.debts FORCE ROW LEVEL SECURITY; ALTER TABLE budgee.obligations FORCE ROW LEVEL SECURITY;");
            foreach (var table in new[] { "payment_corrections", "debt_balance_corrections" })
            {
                migrationBuilder.Sql($"ALTER TABLE budgee.{table} ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.{table} FORCE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($"CREATE POLICY tenant_isolation ON budgee.{table} USING (\"UserId\"::text = current_setting('budgee.user_id', true)) WITH CHECK (\"UserId\"::text = current_setting('budgee.user_id', true));");
                migrationBuilder.Sql($"REVOKE ALL ON budgee.{table} FROM PUBLIC;");
                migrationBuilder.Sql($"DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT ON budgee.{table} TO budgee_api; END IF; END $$;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Financial records release 1 contains immutable payment and correction history. Restore a reviewed backup instead of dropping these columns or tables.");
        }
    }
}
