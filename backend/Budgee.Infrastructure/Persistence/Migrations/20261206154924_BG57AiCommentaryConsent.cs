using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG57AiCommentaryConsent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_consents",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConsentVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    WithdrawnAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UsageOn = table.Column<DateOnly>(type: "date", nullable: true),
                    UsageCount = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_consents", x => x.Id);
                    table.UniqueConstraint("AK_ai_consents_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("ai_consent_usage", "\"UsageCount\" >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ai_consents_UserId",
                schema: "budgee",
                table: "ai_consents",
                column: "UserId",
                unique: true);

            // AI consent is private and tenant-scoped; the runtime role may read, add and update it.
            migrationBuilder.Sql("ALTER TABLE budgee.ai_consents ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.ai_consents FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("CREATE POLICY tenant_isolation ON budgee.ai_consents USING (\"UserId\"::text = current_setting('budgee.user_id', true)) WITH CHECK (\"UserId\"::text = current_setting('budgee.user_id', true));");
            migrationBuilder.Sql("REVOKE ALL ON budgee.ai_consents FROM PUBLIC;");
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.ai_consents TO budgee_api; END IF; END $$;");
            // Account deletion also removes the AI commentary consent and usage row.
            migrationBuilder.Sql(@"
                CREATE OR REPLACE FUNCTION budgee.finish_account_deletion(tenant uuid) RETURNS void LANGUAGE plpgsql
                                SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
                            DECLARE removed integer;
                            BEGIN
                                PERFORM pg_advisory_xact_lock(hashtextextended(tenant::text, 0));
                                IF EXISTS (SELECT 1 FROM budgee.account_deletion_jobs
                                    WHERE ""UserId"" = tenant AND ""Phase"" = 'completed') THEN
                                    RETURN;
                                END IF;
                                IF NOT EXISTS (SELECT 1 FROM budgee.account_deletion_jobs
                                    WHERE ""UserId"" = tenant AND ""Phase"" = 'provider_deleted') THEN
                                    RAISE EXCEPTION 'Provider deletion must finish first';
                                END IF;
                                PERFORM set_config('budgee.user_id', tenant::text, true);
                                -- Corrections reference earlier contributions with RESTRICT FKs.
                                -- Remove leaves first, so one tenant's chain is deleted safely.
                                LOOP
                                    DELETE FROM budgee.savings_contributions s WHERE s.""UserId"" = tenant
                                      AND NOT EXISTS (SELECT 1 FROM budgee.savings_contributions child
                                        WHERE child.""UserId"" = tenant AND child.""OriginalContributionId"" = s.""Id"");
                                    GET DIAGNOSTICS removed = ROW_COUNT;
                                    EXIT WHEN removed = 0;
                                END LOOP;
                                IF EXISTS (SELECT 1 FROM budgee.savings_contributions WHERE ""UserId"" = tenant) THEN
                                    RAISE EXCEPTION 'Contribution dependency remains';
                                END IF;
                                LOOP
                                    DELETE FROM budgee.card_entries e WHERE e.""UserId"" = tenant
                                      AND NOT EXISTS (SELECT 1 FROM budgee.card_entries child
                                        WHERE child.""UserId"" = tenant AND child.""OriginalEntryId"" = e.""Id"");
                                    GET DIAGNOSTICS removed = ROW_COUNT;
                                    EXIT WHEN removed = 0;
                                END LOOP;
                                IF EXISTS (SELECT 1 FROM budgee.card_entries WHERE ""UserId"" = tenant) THEN
                                    RAISE EXCEPTION 'Card entry dependency remains';
                                END IF;
                                DELETE FROM budgee.cards WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.planned_payments WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.payment_corrections WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.debt_balance_corrections WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.payments WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.obligations WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.debts WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.income_events WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.audit_events WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.mutation_receipts WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.savings_goals WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.weekly_reports WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.in_app_notices WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.reminder_settings WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.milestones WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.milestone_settings WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.wallets WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.privacy_consents WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.ai_consents WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.mfa_challenges WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.auth_sessions WHERE ""UserId"" = tenant;
                                DELETE FROM budgee.user_security WHERE ""UserId"" = tenant;
                                UPDATE budgee.account_deletion_jobs SET ""Phase"" = 'completed', ""LeaseUntil"" = NULL,
                                    ""CompletedAt"" = now() WHERE ""UserId"" = tenant;
                            END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_consents",
                schema: "budgee");
        }
    }
}
