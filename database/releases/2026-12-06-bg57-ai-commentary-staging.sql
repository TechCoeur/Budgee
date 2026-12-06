-- Staging-Budgee only. BG-57 optional AI commentary consent. Run once as the schema owner in the Supabase SQL
-- Editor, AFTER the BG-65 staging SQL and BEFORE deploying the API build with BG-57. Generated from EF migration
-- 20261206154924_BG57AiCommentaryConsent. Preflight stops without changes unless BG-65
-- (20261206153654_BG65PlannedPayments) is the latest applied migration. Adds the ai_consents table (private,
-- tenant-scoped, runtime role may select/insert/update) and teaches account deletion to remove it.
-- One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261206153654_BG65PlannedPayments'
     OR to_regclass('budgee.ai_consents') IS NOT NULL THEN
    RAISE EXCEPTION 'BG-57 migration preflight failed; no changes applied';
  END IF;
END $preflight$;

CREATE TABLE budgee.ai_consents (
    "Id" uuid NOT NULL,
    "ConsentVersion" character varying(40) NOT NULL,
    "AcceptedAt" timestamp with time zone NOT NULL,
    "WithdrawnAt" timestamp with time zone,
    "UsageOn" date,
    "UsageCount" integer NOT NULL,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_ai_consents" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_ai_consents_UserId_Id" UNIQUE ("UserId", "Id"),
    CONSTRAINT ai_consent_usage CHECK ("UsageCount" >= 0)
);

CREATE UNIQUE INDEX "IX_ai_consents_UserId" ON budgee.ai_consents ("UserId");

ALTER TABLE budgee.ai_consents ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.ai_consents FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.ai_consents USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.ai_consents FROM PUBLIC;

DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.ai_consents TO budgee_api; END IF; END $$;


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
                                DELETE FROM budgee.planned_payments WHERE "UserId" = tenant;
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
                                DELETE FROM budgee.ai_consents WHERE "UserId" = tenant;
                                DELETE FROM budgee.mfa_challenges WHERE "UserId" = tenant;
                                DELETE FROM budgee.auth_sessions WHERE "UserId" = tenant;
                                DELETE FROM budgee.user_security WHERE "UserId" = tenant;
                                UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                                    "CompletedAt" = now() WHERE "UserId" = tenant;
                            END $$;
            

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261206154924_BG57AiCommentaryConsent', '10.0.12');


DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261206154924_BG57AiCommentaryConsent'
     OR to_regclass('budgee.ai_consents') IS NULL
     OR NOT (SELECT relrowsecurity AND relforcerowsecurity FROM pg_class WHERE oid = 'budgee.ai_consents'::regclass)
     OR position('ai_consents' in pg_get_functiondef('budgee.finish_account_deletion(uuid)'::regprocedure)) = 0
     OR position('planned_payments' in pg_get_functiondef('budgee.finish_account_deletion(uuid)'::regprocedure)) = 0
     OR (EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api')
         AND (NOT has_table_privilege('budgee_api', 'budgee.ai_consents', 'SELECT,INSERT,UPDATE')
              OR has_table_privilege('budgee_api', 'budgee.ai_consents', 'DELETE')
              OR has_table_privilege('budgee_api', 'budgee.ai_consents', 'TRUNCATE'))) THEN
    RAISE EXCEPTION 'BG-57 migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
