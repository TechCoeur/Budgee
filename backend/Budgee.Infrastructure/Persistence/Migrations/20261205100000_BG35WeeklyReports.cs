using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG35WeeklyReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "weekly_reports",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WeekStart = table.Column<DateOnly>(type: "date", nullable: false),
                    WeekEnd = table.Column<DateOnly>(type: "date", nullable: false),
                    Timezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    GeneratedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PolicyVersion = table.Column<int>(type: "integer", nullable: false),
                    IncomeReceivedMinor = table.Column<long>(type: "bigint", nullable: false),
                    ExpensePaymentsMinor = table.Column<long>(type: "bigint", nullable: false),
                    DebtPaymentsMinor = table.Column<long>(type: "bigint", nullable: false),
                    DebtPrincipalMinor = table.Column<long>(type: "bigint", nullable: false),
                    DebtInterestMinor = table.Column<long>(type: "bigint", nullable: false),
                    DebtFeesMinor = table.Column<long>(type: "bigint", nullable: false),
                    DebtUnallocatedMinor = table.Column<long>(type: "bigint", nullable: false),
                    CorrectionsMinor = table.Column<long>(type: "bigint", nullable: false),
                    NetOutflowMinor = table.Column<long>(type: "bigint", nullable: false),
                    SavingsContributedMinor = table.Column<long>(type: "bigint", nullable: false),
                    SavingsCorrectedMinor = table.Column<long>(type: "bigint", nullable: false),
                    PaymentCount = table.Column<int>(type: "integer", nullable: false),
                    CorrectionCount = table.Column<int>(type: "integer", nullable: false),
                    DetailJson = table.Column<string>(type: "jsonb", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_weekly_reports", x => x.Id);
                    table.UniqueConstraint("AK_weekly_reports_UserId_Id", x => new { x.UserId, x.Id });
                });

            migrationBuilder.CreateIndex(
                name: "IX_weekly_reports_UserId",
                schema: "budgee",
                table: "weekly_reports",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_weekly_reports_UserId_WeekStart",
                schema: "budgee",
                table: "weekly_reports",
                columns: new[] { "UserId", "WeekStart" },
                unique: true);

            migrationBuilder.Sql("ALTER TABLE budgee.weekly_reports ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.weekly_reports FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("CREATE POLICY tenant_isolation ON budgee.weekly_reports USING (\"UserId\"::text = current_setting('budgee.user_id', true)) WITH CHECK (\"UserId\"::text = current_setting('budgee.user_id', true));");
            migrationBuilder.Sql("REVOKE ALL ON budgee.weekly_reports FROM PUBLIC;");
            // Snapshots are immutable: the runtime role may only read and insert.
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT ON budgee.weekly_reports TO budgee_api; END IF; END $$;");
            migrationBuilder.Sql(EnqueueWeeklySql);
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
                                DELETE FROM budgee.weekly_reports WHERE "UserId" = tenant;
                                DELETE FROM budgee.wallets WHERE "UserId" = tenant;
                                DELETE FROM budgee.privacy_consents WHERE "UserId" = tenant;
                                UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                                    "CompletedAt" = now() WHERE "UserId" = tenant;
                            END $$;
                """);
        }

        // Adds a weekly_report job for the last completed local Monday–Sunday week. It is
        // offered daily but deduplicated per week, so a missed Monday is caught up later.
        public const string EnqueueWeeklySql = """
            CREATE OR REPLACE FUNCTION budgee.enqueue_due_jobs() RETURNS integer LANGUAGE plpgsql
                SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
            DECLARE created integer := 0; added integer; s record; local_today date; last_week date;
            BEGIN
                DELETE FROM budgee.job_schedules js USING budgee.account_deletion_jobs d
                    WHERE d."UserId" = js."UserId";
                FOR s IN SELECT * FROM budgee.job_schedules
                         WHERE "NextDailyOn" <= (now() AT TIME ZONE "Timezone")::date
                         FOR UPDATE SKIP LOCKED LOOP
                    local_today := (now() AT TIME ZONE s."Timezone")::date;
                    last_week := date_trunc('week', local_today)::date - 7;
                    INSERT INTO budgee.scheduled_jobs ("Kind", "DedupKey", "UserId", "RunOn")
                        VALUES ('recurrence_extension', 'recurrence_extension:' || s."UserId" || ':' || local_today, s."UserId", local_today)
                        ON CONFLICT ("DedupKey") DO NOTHING;
                    GET DIAGNOSTICS added = ROW_COUNT;
                    created := created + added;
                    INSERT INTO budgee.scheduled_jobs ("Kind", "DedupKey", "UserId", "RunOn")
                        VALUES ('weekly_report', 'weekly_report:' || s."UserId" || ':' || last_week, s."UserId", last_week)
                        ON CONFLICT ("DedupKey") DO NOTHING;
                    GET DIAGNOSTICS added = ROW_COUNT;
                    created := created + added;
                    UPDATE budgee.job_schedules SET "NextDailyOn" = local_today + 1 WHERE "UserId" = s."UserId";
                END LOOP;
                RETURN created;
            END $$;
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Weekly reports are immutable snapshots. Use a reviewed forward migration.");
        }
    }
}
