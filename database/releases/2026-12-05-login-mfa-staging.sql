-- Staging-Budgee only. Login MFA by email code and the 15-day session cap. Run once as the schema owner in the
-- Supabase SQL Editor BEFORE deploying the API build that asks for email codes. Generated from EF migration
-- 20261205150000_SecurityMfaSessions. Preflight stops without changes unless BG-56
-- (20261205140000_BG56DebtPaymentEvidence) is the latest applied migration. One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205140000_BG56DebtPaymentEvidence'
     OR to_regclass('budgee.auth_sessions') IS NOT NULL
     OR to_regclass('budgee.mfa_challenges') IS NOT NULL THEN
    RAISE EXCEPTION 'Login MFA migration preflight failed; no changes applied';
  END IF;
END $preflight$;

CREATE TABLE budgee.auth_sessions (
    "SessionId" uuid PRIMARY KEY,
    "UserId" uuid NOT NULL,
    "Factor" text NOT NULL,
    "VerifiedAt" timestamptz NOT NULL,
    "ExpiresAt" timestamptz NOT NULL,
    "RevokedAt" timestamptz,
    CONSTRAINT auth_session_factor CHECK ("Factor" IN ('email')),
    CONSTRAINT auth_session_window CHECK ("ExpiresAt" > "VerifiedAt")
);
CREATE INDEX "IX_auth_sessions_UserId" ON budgee.auth_sessions ("UserId");
CREATE TABLE budgee.mfa_challenges (
    "Id" uuid PRIMARY KEY,
    "UserId" uuid NOT NULL,
    "SessionId" uuid NOT NULL,
    "Factor" text NOT NULL,
    "Salt" bytea NOT NULL,
    "CodeHash" bytea NOT NULL,
    "CreatedAt" timestamptz NOT NULL,
    "ExpiresAt" timestamptz NOT NULL,
    "Attempts" integer NOT NULL DEFAULT 0,
    "ClosedAt" timestamptz,
    CONSTRAINT mfa_challenge_factor CHECK ("Factor" IN ('email')),
    CONSTRAINT mfa_challenge_attempts CHECK ("Attempts" BETWEEN 0 AND 5),
    CONSTRAINT mfa_challenge_hash CHECK (octet_length("Salt") = 16 AND octet_length("CodeHash") = 32)
);
CREATE INDEX "IX_mfa_challenges_UserId_CreatedAt" ON budgee.mfa_challenges ("UserId", "CreatedAt");

ALTER TABLE budgee.auth_sessions ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.auth_sessions FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.auth_sessions USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.auth_sessions FROM PUBLIC;

ALTER TABLE budgee.mfa_challenges ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.mfa_challenges FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.mfa_challenges USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.mfa_challenges FROM PUBLIC;

DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.auth_sessions, budgee.mfa_challenges TO budgee_api; END IF; END $$;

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
                    UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                        "CompletedAt" = now() WHERE "UserId" = tenant;
                END $$;

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261205150000_SecurityMfaSessions', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205150000_SecurityMfaSessions'
     OR (SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
         WHERE n.nspname = 'budgee' AND c.relname IN ('auth_sessions', 'mfa_challenges')
           AND c.relrowsecurity AND c.relforcerowsecurity) <> 2
     OR (SELECT count(*) FROM pg_policies WHERE schemaname = 'budgee' AND tablename IN ('auth_sessions', 'mfa_challenges')
         AND policyname = 'tenant_isolation') <> 2
     OR position('budgee.auth_sessions' IN pg_get_functiondef('budgee.finish_account_deletion(uuid)'::regprocedure)) = 0
     OR (EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api')
         AND (NOT has_table_privilege('budgee_api', 'budgee.auth_sessions', 'SELECT')
              OR NOT has_table_privilege('budgee_api', 'budgee.auth_sessions', 'INSERT')
              OR NOT has_table_privilege('budgee_api', 'budgee.auth_sessions', 'UPDATE')
              OR NOT has_table_privilege('budgee_api', 'budgee.mfa_challenges', 'SELECT')
              OR NOT has_table_privilege('budgee_api', 'budgee.mfa_challenges', 'INSERT')
              OR NOT has_table_privilege('budgee_api', 'budgee.mfa_challenges', 'UPDATE')
              OR has_table_privilege('budgee_api', 'budgee.auth_sessions', 'DELETE,TRUNCATE')
              OR has_table_privilege('budgee_api', 'budgee.mfa_challenges', 'DELETE,TRUNCATE'))) THEN
    RAISE EXCEPTION 'Login MFA migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
