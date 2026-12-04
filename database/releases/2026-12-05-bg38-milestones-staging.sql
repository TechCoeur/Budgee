-- Staging-Budgee only. BG-38 milestones. Run once as the schema owner in the Supabase SQL Editor
-- BEFORE deploying the API build with milestones. Generated from EF migration
-- 20261205120000_BG38Milestones. Preflight stops without changes unless BG-34
-- (20261205110000_BG34InAppReminders) is the latest applied migration. One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205110000_BG34InAppReminders'
     OR to_regclass('budgee.milestones') IS NOT NULL
     OR to_regclass('budgee.milestone_settings') IS NOT NULL THEN
    RAISE EXCEPTION 'BG-38 migration preflight failed; no changes applied';
  END IF;
END $preflight$;

CREATE TABLE budgee.milestone_settings (
    "Id" uuid NOT NULL,
    "Enabled" boolean NOT NULL,
    "UpdatedAt" timestamp with time zone NOT NULL,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_milestone_settings" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_milestone_settings_UserId_Id" UNIQUE ("UserId", "Id")
);

CREATE TABLE budgee.milestones (
    "Id" uuid NOT NULL,
    "Code" character varying(40) NOT NULL,
    "DedupKey" character varying(120) NOT NULL,
    "SubjectId" uuid,
    "EarnedOn" date NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "WithdrawnAt" timestamp with time zone,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_milestones" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_milestones_UserId_Id" UNIQUE ("UserId", "Id")
);

CREATE UNIQUE INDEX "IX_milestone_settings_UserId" ON budgee.milestone_settings ("UserId");

CREATE INDEX "IX_milestones_UserId" ON budgee.milestones ("UserId");

CREATE UNIQUE INDEX "IX_milestones_UserId_DedupKey" ON budgee.milestones ("UserId", "DedupKey");

ALTER TABLE budgee.milestone_settings ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.milestone_settings FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.milestone_settings USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.milestone_settings FROM PUBLIC;

ALTER TABLE budgee.milestones ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.milestones FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.milestones USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.milestones FROM PUBLIC;

DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.milestone_settings, budgee.milestones TO budgee_api; END IF; END $$;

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
                DELETE FROM budgee.milestones WHERE "UserId" = tenant;
                DELETE FROM budgee.milestone_settings WHERE "UserId" = tenant;
                DELETE FROM budgee.wallets WHERE "UserId" = tenant;
                DELETE FROM budgee.privacy_consents WHERE "UserId" = tenant;
                UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                    "CompletedAt" = now() WHERE "UserId" = tenant;
            END $$;

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261205120000_BG38Milestones', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205120000_BG38Milestones'
     OR (SELECT count(*) FROM pg_class WHERE oid IN ('budgee.milestones'::regclass, 'budgee.milestone_settings'::regclass)
         AND relrowsecurity AND relforcerowsecurity) <> 2
     OR (SELECT count(*) FROM pg_policies WHERE schemaname = 'budgee' AND tablename IN ('milestones', 'milestone_settings')
         AND policyname = 'tenant_isolation') <> 2
     OR position('budgee.milestones' IN pg_get_functiondef('budgee.finish_account_deletion(uuid)'::regprocedure)) = 0
     OR position('milestone_settings' IN pg_get_functiondef('budgee.finish_account_deletion(uuid)'::regprocedure)) = 0 THEN
    RAISE EXCEPTION 'BG-38 migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
