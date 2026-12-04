using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG40Cards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cards",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Institution = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LastFour = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    DebtId = table.Column<Guid>(type: "uuid", nullable: true),
                    Period = table.Column<int>(type: "integer", nullable: false),
                    CutoffDay = table.Column<int>(type: "integer", nullable: true),
                    DueDay = table.Column<int>(type: "integer", nullable: true),
                    CapMinor = table.Column<long>(type: "bigint", nullable: false),
                    WarningPercent = table.Column<int>(type: "integer", nullable: false),
                    AlertsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cards", x => x.Id);
                    table.UniqueConstraint("AK_cards_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("card_guardrails", "\"CapMinor\" > 0 AND \"WarningPercent\" BETWEEN 1 AND 99 AND (\"CutoffDay\" IS NULL OR \"CutoffDay\" BETWEEN 1 AND 31) AND (\"DueDay\" IS NULL OR \"DueDay\" BETWEEN 1 AND 31)");
                    table.ForeignKey(
                        name: "FK_cards_debts_UserId_DebtId",
                        columns: x => new { x.UserId, x.DebtId },
                        principalSchema: "budgee",
                        principalTable: "debts",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "card_entries",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CardId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    OriginalEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                    PaymentId = table.Column<Guid>(type: "uuid", nullable: true),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    ActualOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_card_entries", x => x.Id);
                    table.UniqueConstraint("AK_card_entries_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("card_entry_amount", "\"AmountMinor\" > 0");
                    table.ForeignKey(
                        name: "FK_card_entries_card_entries_UserId_OriginalEntryId",
                        columns: x => new { x.UserId, x.OriginalEntryId },
                        principalSchema: "budgee",
                        principalTable: "card_entries",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_card_entries_cards_UserId_CardId",
                        columns: x => new { x.UserId, x.CardId },
                        principalSchema: "budgee",
                        principalTable: "cards",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_card_entries_payments_UserId_PaymentId",
                        columns: x => new { x.UserId, x.PaymentId },
                        principalSchema: "budgee",
                        principalTable: "payments",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_card_entries_UserId",
                schema: "budgee",
                table: "card_entries",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_card_entries_UserId_CardId_ActualOn",
                schema: "budgee",
                table: "card_entries",
                columns: new[] { "UserId", "CardId", "ActualOn" });

            migrationBuilder.CreateIndex(
                name: "IX_card_entries_UserId_OriginalEntryId",
                schema: "budgee",
                table: "card_entries",
                columns: new[] { "UserId", "OriginalEntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_card_entries_UserId_PaymentId",
                schema: "budgee",
                table: "card_entries",
                columns: new[] { "UserId", "PaymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_cards_UserId",
                schema: "budgee",
                table: "cards",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_cards_UserId_DebtId",
                schema: "budgee",
                table: "cards",
                columns: new[] { "UserId", "DebtId" },
                unique: true);
            foreach (var table in new[] { "cards", "card_entries" })
            {
                migrationBuilder.Sql($"ALTER TABLE budgee.{table} ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.{table} FORCE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($"CREATE POLICY tenant_isolation ON budgee.{table} USING (\"UserId\"::text = current_setting('budgee.user_id', true)) WITH CHECK (\"UserId\"::text = current_setting('budgee.user_id', true));");
                migrationBuilder.Sql($"REVOKE ALL ON budgee.{table} FROM PUBLIC;");
            }
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.cards TO budgee_api; GRANT SELECT, INSERT ON budgee.card_entries TO budgee_api; END IF; END $$;");
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION budgee.finish_account_deletion(tenant uuid) RETURNS void LANGUAGE plpgsql
                                SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
                            DECLARE removed integer;
                            BEGIN
                                PERFORM pg_advisory_xact_lock(hashtextextended(tenant::text, 0));
                                IF EXISTS (SELECT 1 FROM budgee.account_deletion_jobs
                                    WHERE "UserId" = tenant AND "Phase" = 'completed') THEN
                                    RETURN;
                                END IF;
                                IF NOT EXISTS (SELECT 1 FROM budgee.account_deletion_jobs
                                    WHERE "UserId" = tenant AND "Phase" = 'provider_deleted') THEN
                                    RAISE EXCEPTION 'Provider deletion must finish first';
                                END IF;
                                PERFORM set_config('budgee.user_id', tenant::text, true);
                                -- Corrections reference earlier contributions with RESTRICT FKs.
                                -- Remove leaves first, so one tenant's chain is deleted safely.
                                LOOP
                                    DELETE FROM budgee.savings_contributions s WHERE s."UserId" = tenant
                                      AND NOT EXISTS (SELECT 1 FROM budgee.savings_contributions child
                                        WHERE child."UserId" = tenant AND child."OriginalContributionId" = s."Id");
                                    GET DIAGNOSTICS removed = ROW_COUNT;
                                    EXIT WHEN removed = 0;
                                END LOOP;
                                IF EXISTS (SELECT 1 FROM budgee.savings_contributions WHERE "UserId" = tenant) THEN
                                    RAISE EXCEPTION 'Contribution dependency remains';
                                END IF;
                                LOOP
                                    DELETE FROM budgee.card_entries e WHERE e."UserId" = tenant
                                      AND NOT EXISTS (SELECT 1 FROM budgee.card_entries child
                                        WHERE child."UserId" = tenant AND child."OriginalEntryId" = e."Id");
                                    GET DIAGNOSTICS removed = ROW_COUNT;
                                    EXIT WHEN removed = 0;
                                END LOOP;
                                IF EXISTS (SELECT 1 FROM budgee.card_entries WHERE "UserId" = tenant) THEN
                                    RAISE EXCEPTION 'Card entry dependency remains';
                                END IF;
                                DELETE FROM budgee.cards WHERE "UserId" = tenant;
                                DELETE FROM budgee.payment_corrections WHERE "UserId" = tenant;
                                DELETE FROM budgee.debt_balance_corrections WHERE "UserId" = tenant;
                                DELETE FROM budgee.payments WHERE "UserId" = tenant;
                                DELETE FROM budgee.obligations WHERE "UserId" = tenant;
                                DELETE FROM budgee.debts WHERE "UserId" = tenant;
                                DELETE FROM budgee.income_events WHERE "UserId" = tenant;
                                DELETE FROM budgee.audit_events WHERE "UserId" = tenant;
                                DELETE FROM budgee.mutation_receipts WHERE "UserId" = tenant;
                                DELETE FROM budgee.savings_goals WHERE "UserId" = tenant;
                                DELETE FROM budgee.wallets WHERE "UserId" = tenant;
                                DELETE FROM budgee.privacy_consents WHERE "UserId" = tenant;
                                UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                                    "CompletedAt" = now() WHERE "UserId" = tenant;
                            END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Card financial entries are immutable. Restore a reviewed backup instead of dropping their history.");
        }
    }
}
