-- Staging-Budgee only. BG-35 weekly reports. Run once as the schema owner in the Supabase SQL Editor
-- BEFORE deploying the API build with weekly reports. Generated from EF migration
-- 20261205100000_BG35WeeklyReports. Preflight stops without changes unless BG-33
-- (20261205090000_BG33ScheduledJobs) is the latest applied migration. One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205090000_BG33ScheduledJobs'
     OR to_regclass('budgee.scheduled_jobs') IS NULL
     OR to_regclass('budgee.weekly_reports') IS NOT NULL THEN
    RAISE EXCEPTION 'BG-35 migration preflight failed; no changes applied';
  END IF;
END $preflight$;

CREATE TABLE budgee.weekly_reports (
    "Id" uuid NOT NULL,
    "WeekStart" date NOT NULL,
    "WeekEnd" date NOT NULL,
    "Timezone" character varying(64) NOT NULL,
    "GeneratedAt" timestamp with time zone NOT NULL,
    "PolicyVersion" integer NOT NULL,
    "IncomeReceivedMinor" bigint NOT NULL,
    "ExpensePaymentsMinor" bigint NOT NULL,
    "DebtPaymentsMinor" bigint NOT NULL,
    "DebtPrincipalMinor" bigint NOT NULL,
    "DebtInterestMinor" bigint NOT NULL,
    "DebtFeesMinor" bigint NOT NULL,
    "DebtUnallocatedMinor" bigint NOT NULL,
    "CorrectionsMinor" bigint NOT NULL,
    "NetOutflowMinor" bigint NOT NULL,
    "SavingsContributedMinor" bigint NOT NULL,
    "SavingsCorrectedMinor" bigint NOT NULL,
    "PaymentCount" integer NOT NULL,
    "CorrectionCount" integer NOT NULL,
    "DetailJson" jsonb NOT NULL,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_weekly_reports" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_weekly_reports_UserId_Id" UNIQUE ("UserId", "Id")
);

CREATE INDEX "IX_weekly_reports_UserId" ON budgee.weekly_reports ("UserId");

CREATE UNIQUE INDEX "IX_weekly_reports_UserId_WeekStart" ON budgee.weekly_reports ("UserId", "WeekStart");

ALTER TABLE budgee.weekly_reports ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.weekly_reports FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.weekly_reports USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.weekly_reports FROM PUBLIC;

DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT ON budgee.weekly_reports TO budgee_api; END IF; END $$;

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

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261205100000_BG35WeeklyReports', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205100000_BG35WeeklyReports'
     OR NOT EXISTS (SELECT FROM pg_class WHERE oid = 'budgee.weekly_reports'::regclass AND relrowsecurity AND relforcerowsecurity)
     OR NOT EXISTS (SELECT FROM pg_policies WHERE schemaname = 'budgee' AND tablename = 'weekly_reports' AND policyname = 'tenant_isolation')
     OR position('weekly_reports' IN pg_get_functiondef('budgee.finish_account_deletion(uuid)'::regprocedure)) = 0
     OR position('weekly_report' IN pg_get_functiondef('budgee.enqueue_due_jobs()'::regprocedure)) = 0
     OR (EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api')
         AND (NOT has_table_privilege('budgee_api', 'budgee.weekly_reports', 'SELECT,INSERT')
              OR has_table_privilege('budgee_api', 'budgee.weekly_reports', 'UPDATE')
              OR has_table_privilege('budgee_api', 'budgee.weekly_reports', 'DELETE'))) THEN
    RAISE EXCEPTION 'BG-35 migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
