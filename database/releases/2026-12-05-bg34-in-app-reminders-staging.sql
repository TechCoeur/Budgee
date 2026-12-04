-- Staging-Budgee only. BG-34 in-app reminders. Run once as the schema owner in the Supabase SQL Editor
-- BEFORE deploying the API build with reminders. Generated from EF migration
-- 20261205110000_BG34InAppReminders. Preflight stops without changes unless BG-35
-- (20261205100000_BG35WeeklyReports) is the latest applied migration. One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205100000_BG35WeeklyReports'
     OR to_regclass('budgee.in_app_notices') IS NOT NULL THEN
    RAISE EXCEPTION 'BG-34 migration preflight failed; no changes applied';
  END IF;
END $preflight$;

CREATE TABLE budgee.in_app_notices (
    "Id" uuid NOT NULL,
    "Kind" integer NOT NULL,
    "DedupKey" character varying(120) NOT NULL,
    "SubjectId" uuid NOT NULL,
    "On" date NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "ReadAt" timestamp with time zone,
    "DismissedAt" timestamp with time zone,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_in_app_notices" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_in_app_notices_UserId_Id" UNIQUE ("UserId", "Id")
);

CREATE TABLE budgee.reminder_settings (
    "Id" uuid NOT NULL,
    "PaymentDueEnabled" boolean NOT NULL,
    "ShortageEnabled" boolean NOT NULL,
    "WeeklyReportEnabled" boolean NOT NULL,
    "LeadDays" integer NOT NULL,
    "UpdatedAt" timestamp with time zone NOT NULL,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_reminder_settings" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_reminder_settings_UserId_Id" UNIQUE ("UserId", "Id"),
    CONSTRAINT reminder_lead_days CHECK ("LeadDays" BETWEEN 0 AND 7)
);

CREATE INDEX "IX_in_app_notices_UserId" ON budgee.in_app_notices ("UserId");

CREATE UNIQUE INDEX "IX_in_app_notices_UserId_DedupKey" ON budgee.in_app_notices ("UserId", "DedupKey");

CREATE UNIQUE INDEX "IX_reminder_settings_UserId" ON budgee.reminder_settings ("UserId");

ALTER TABLE budgee.reminder_settings ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.reminder_settings FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.reminder_settings USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.reminder_settings FROM PUBLIC;

ALTER TABLE budgee.in_app_notices ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.in_app_notices FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.in_app_notices USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.in_app_notices FROM PUBLIC;

DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.reminder_settings, budgee.in_app_notices TO budgee_api; END IF; END $$;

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

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261205110000_BG34InAppReminders', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205110000_BG34InAppReminders'
     OR (SELECT count(*) FROM pg_class WHERE oid IN ('budgee.in_app_notices'::regclass, 'budgee.reminder_settings'::regclass)
         AND relrowsecurity AND relforcerowsecurity) <> 2
     OR (SELECT count(*) FROM pg_policies WHERE schemaname = 'budgee' AND tablename IN ('in_app_notices', 'reminder_settings')
         AND policyname = 'tenant_isolation') <> 2
     OR position('in_app_notices' IN pg_get_functiondef('budgee.finish_account_deletion(uuid)'::regprocedure)) = 0
     OR position('daily_reminders' IN pg_get_functiondef('budgee.enqueue_due_jobs()'::regprocedure)) = 0 THEN
    RAISE EXCEPTION 'BG-34 migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
