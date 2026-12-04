using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG34InAppReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "in_app_notices",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    DedupKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    On = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DismissedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_in_app_notices", x => x.Id);
                    table.UniqueConstraint("AK_in_app_notices_UserId_Id", x => new { x.UserId, x.Id });
                });

            migrationBuilder.CreateTable(
                name: "reminder_settings",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentDueEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    ShortageEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    WeeklyReportEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LeadDays = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reminder_settings", x => x.Id);
                    table.UniqueConstraint("AK_reminder_settings_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("reminder_lead_days", "\"LeadDays\" BETWEEN 0 AND 7");
                });

            migrationBuilder.CreateIndex(
                name: "IX_in_app_notices_UserId",
                schema: "budgee",
                table: "in_app_notices",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_in_app_notices_UserId_DedupKey",
                schema: "budgee",
                table: "in_app_notices",
                columns: new[] { "UserId", "DedupKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reminder_settings_UserId",
                schema: "budgee",
                table: "reminder_settings",
                column: "UserId",
                unique: true);

            foreach (var table in new[] { "reminder_settings", "in_app_notices" })
            {
                migrationBuilder.Sql($"ALTER TABLE budgee.{table} ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.{table} FORCE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($"CREATE POLICY tenant_isolation ON budgee.{table} USING (\"UserId\"::text = current_setting('budgee.user_id', true)) WITH CHECK (\"UserId\"::text = current_setting('budgee.user_id', true));");
                migrationBuilder.Sql($"REVOKE ALL ON budgee.{table} FROM PUBLIC;");
            }
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.reminder_settings, budgee.in_app_notices TO budgee_api; END IF; END $$;");
            migrationBuilder.Sql(EnqueueSql);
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
                                DELETE FROM budgee.in_app_notices WHERE "UserId" = tenant;
                                DELETE FROM budgee.reminder_settings WHERE "UserId" = tenant;
                                DELETE FROM budgee.wallets WHERE "UserId" = tenant;
                                DELETE FROM budgee.privacy_consents WHERE "UserId" = tenant;
                                UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                                    "CompletedAt" = now() WHERE "UserId" = tenant;
                            END $$;
                """);
        }

        // Adds a daily_reminders job per tenant and local day (in-app notices only).
        public const string EnqueueSql = """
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
                    INSERT INTO budgee.scheduled_jobs ("Kind", "DedupKey", "UserId", "RunOn")
                        VALUES ('daily_reminders', 'daily_reminders:' || s."UserId" || ':' || local_today, s."UserId", local_today)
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
            throw new NotSupportedException("Use a reviewed forward migration.");
        }
    }
}
