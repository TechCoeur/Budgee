using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialBudget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "budgee");

            migrationBuilder.CreateTable(
                name: "audit_events",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_events", x => x.Id);
                    table.UniqueConstraint("AK_audit_events_UserId_Id", x => new { x.UserId, x.Id });
                });

            migrationBuilder.CreateTable(
                name: "debts",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    BalanceMinor = table.Column<long>(type: "bigint", nullable: false),
                    MinimumMinor = table.Column<long>(type: "bigint", nullable: false),
                    AnnualRateBps = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_debts", x => x.Id);
                    table.UniqueConstraint("AK_debts_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("debt_amounts", "\"BalanceMinor\" >= 0 AND \"MinimumMinor\" > 0 AND \"AnnualRateBps\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "income_events",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    ExpectedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_income_events", x => x.Id);
                    table.UniqueConstraint("AK_income_events_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("income_amount", "\"AmountMinor\" > 0");
                });

            migrationBuilder.CreateTable(
                name: "mutation_receipts",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<Guid>(type: "uuid", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ResultJson = table.Column<string>(type: "text", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mutation_receipts", x => x.Id);
                    table.UniqueConstraint("AK_mutation_receipts_UserId_Id", x => new { x.UserId, x.Id });
                });

            migrationBuilder.CreateTable(
                name: "wallets",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Timezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AvailableMinor = table.Column<long>(type: "bigint", nullable: false),
                    BufferMinor = table.Column<long>(type: "bigint", nullable: false),
                    PlannedSavingsMinor = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_wallets", x => x.Id);
                    table.UniqueConstraint("AK_wallets_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("wallet_amounts", "\"AvailableMinor\" >= 0 AND \"BufferMinor\" >= 0 AND \"PlannedSavingsMinor\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "obligations",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SeriesId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    PaidMinor = table.Column<long>(type: "bigint", nullable: false),
                    ReservedMinor = table.Column<long>(type: "bigint", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DebtId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_obligations", x => x.Id);
                    table.UniqueConstraint("AK_obligations_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("obligation_amounts", "\"AmountMinor\" > 0 AND \"PaidMinor\" >= 0 AND \"PaidMinor\" <= \"AmountMinor\" AND \"ReservedMinor\" >= 0 AND \"ReservedMinor\" <= \"AmountMinor\" - \"PaidMinor\"");
                    table.ForeignKey(
                        name: "FK_obligations_debts_UserId_DebtId",
                        columns: x => new { x.UserId, x.DebtId },
                        principalSchema: "budgee",
                        principalTable: "debts",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payments",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ObligationId = table.Column<Guid>(type: "uuid", nullable: false),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments", x => x.Id);
                    table.UniqueConstraint("AK_payments_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("payment_amount", "\"AmountMinor\" > 0");
                    table.ForeignKey(
                        name: "FK_payments_obligations_UserId_ObligationId",
                        columns: x => new { x.UserId, x.ObligationId },
                        principalSchema: "budgee",
                        principalTable: "obligations",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_audit_events_UserId",
                schema: "budgee",
                table: "audit_events",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_debts_UserId",
                schema: "budgee",
                table: "debts",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_income_events_UserId",
                schema: "budgee",
                table: "income_events",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_income_events_UserId_SourceId_ExpectedOn",
                schema: "budgee",
                table: "income_events",
                columns: new[] { "UserId", "SourceId", "ExpectedOn" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mutation_receipts_UserId",
                schema: "budgee",
                table: "mutation_receipts",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_mutation_receipts_UserId_Key",
                schema: "budgee",
                table: "mutation_receipts",
                columns: new[] { "UserId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_obligations_UserId",
                schema: "budgee",
                table: "obligations",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_obligations_UserId_DebtId",
                schema: "budgee",
                table: "obligations",
                columns: new[] { "UserId", "DebtId" });

            migrationBuilder.CreateIndex(
                name: "IX_obligations_UserId_SeriesId_DueOn",
                schema: "budgee",
                table: "obligations",
                columns: new[] { "UserId", "SeriesId", "DueOn" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payments_UserId",
                schema: "budgee",
                table: "payments",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_UserId_ObligationId",
                schema: "budgee",
                table: "payments",
                columns: new[] { "UserId", "ObligationId" });

            migrationBuilder.CreateIndex(
                name: "IX_wallets_UserId",
                schema: "budgee",
                table: "wallets",
                column: "UserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_events",
                schema: "budgee");

            migrationBuilder.DropTable(
                name: "income_events",
                schema: "budgee");

            migrationBuilder.DropTable(
                name: "mutation_receipts",
                schema: "budgee");

            migrationBuilder.DropTable(
                name: "payments",
                schema: "budgee");

            migrationBuilder.DropTable(
                name: "wallets",
                schema: "budgee");

            migrationBuilder.DropTable(
                name: "obligations",
                schema: "budgee");

            migrationBuilder.DropTable(
                name: "debts",
                schema: "budgee");
        }
    }
}
