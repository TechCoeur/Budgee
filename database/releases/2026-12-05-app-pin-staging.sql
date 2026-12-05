-- Staging-Budgee only. Optional app PIN. Run once as the schema owner in the Supabase SQL Editor, AFTER
-- 01-login-mfa-staging.sql and BEFORE deploying the API build with the PIN. Generated from EF migration
-- 20261205160000_SecurityAppPin. Preflight stops without changes unless the login MFA migration
-- (20261205150000_SecurityMfaSessions) is the latest applied migration. One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205150000_SecurityMfaSessions'
     OR to_regclass('budgee.user_security') IS NOT NULL
     OR EXISTS (SELECT FROM information_schema.columns WHERE table_schema = 'budgee' AND table_name = 'auth_sessions'
                AND column_name = 'UnlockHash') THEN
    RAISE EXCEPTION 'App PIN migration preflight failed; no changes applied';
  END IF;
END $preflight$;

CREATE TABLE budgee.user_security (
    "UserId" uuid PRIMARY KEY,
    "PinSalt" bytea,
    "PinHash" bytea,
    "PinFailedAttempts" integer NOT NULL DEFAULT 0,
    "PinPromptedAt" timestamptz,
    "PinUpdatedAt" timestamptz,
    CONSTRAINT user_security_pin CHECK (("PinHash" IS NULL) = ("PinSalt" IS NULL)
        AND ("PinHash" IS NULL OR (octet_length("PinHash") = 32 AND octet_length("PinSalt") = 16))),
    CONSTRAINT user_security_attempts CHECK ("PinFailedAttempts" BETWEEN 0 AND 5)
);
ALTER TABLE budgee.auth_sessions ADD "UnlockHash" bytea;
ALTER TABLE budgee.auth_sessions ADD CONSTRAINT auth_session_unlock CHECK ("UnlockHash" IS NULL OR octet_length("UnlockHash") = 32);
ALTER TABLE budgee.user_security ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.user_security FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON budgee.user_security USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));
REVOKE ALL ON budgee.user_security FROM PUBLIC;
DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.user_security TO budgee_api; END IF; END $$;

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
                    DELETE FROM budgee.mfa_challenges WHERE "UserId" = tenant;
                    DELETE FROM budgee.auth_sessions WHERE "UserId" = tenant;
                    DELETE FROM budgee.user_security WHERE "UserId" = tenant;
                    UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                        "CompletedAt" = now() WHERE "UserId" = tenant;
                END $$;

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261205160000_SecurityAppPin', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205160000_SecurityAppPin'
     OR NOT EXISTS (SELECT FROM information_schema.columns WHERE table_schema = 'budgee' AND table_name = 'auth_sessions'
                    AND column_name = 'UnlockHash')
     OR NOT EXISTS (SELECT FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'budgee' AND c.relname = 'user_security' AND c.relrowsecurity AND c.relforcerowsecurity)
     OR (SELECT count(*) FROM pg_policies WHERE schemaname = 'budgee' AND tablename = 'user_security'
         AND policyname = 'tenant_isolation') <> 1
     OR position('budgee.user_security' IN pg_get_functiondef('budgee.finish_account_deletion(uuid)'::regprocedure)) = 0
     OR (EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api')
         AND (NOT has_table_privilege('budgee_api', 'budgee.user_security', 'SELECT')
              OR NOT has_table_privilege('budgee_api', 'budgee.user_security', 'INSERT')
              OR NOT has_table_privilege('budgee_api', 'budgee.user_security', 'UPDATE')
              OR has_table_privilege('budgee_api', 'budgee.user_security', 'DELETE,TRUNCATE'))) THEN
    RAISE EXCEPTION 'App PIN migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
