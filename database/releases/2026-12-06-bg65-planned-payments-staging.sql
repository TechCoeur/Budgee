-- Staging-Budgee only. BG-65 planned early/bulk payments and set-asides. Run once as the schema owner in the
-- Supabase SQL Editor, AFTER the BG-62 staging SQL and BEFORE deploying the API build with BG-65. Generated
-- from EF migration 20261206153654_BG65PlannedPayments. Preflight stops without changes unless BG-62
-- (20261206153032_BG62Bills) is the latest applied migration. Adds the planned_payments table (private,
-- tenant-scoped, runtime role may select/insert/update) and teaches account deletion to remove it.
-- One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261206153032_BG62Bills'
     OR to_regclass('budgee.planned_payments') IS NOT NULL THEN
    RAISE EXCEPTION 'BG-65 migration preflight failed; no changes applied';
  END IF;
END $preflight$;


CREATE TABLE budgee.planned_payments (
    "Id" uuid NOT NULL,
    "Name" character varying(100) NOT NULL,
    "DebtId" uuid,
    "ObligationId" uuid,
    "TargetMinor" bigint NOT NULL,
    "TargetOn" date NOT NULL,
    "StartOn" date NOT NULL,
    "Mode" integer NOT NULL,
    "FixedMinor" bigint,
    "Status" integer NOT NULL,
    "PaymentId" uuid,
    "CreatedAt" timestamp with time zone NOT NULL,
    "ClosedAt" timestamp with time zone,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_planned_payments" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_planned_payments_UserId_Id" UNIQUE ("UserId", "Id"),
    CONSTRAINT planned_payment_terms CHECK ("TargetMinor" > 0 AND ("FixedMinor" IS NULL OR ("FixedMinor" > 0 AND "FixedMinor" <= "TargetMinor")) AND ("DebtId" IS NULL) <> ("ObligationId" IS NULL) AND "TargetOn" >= "StartOn"),
    CONSTRAINT "FK_planned_payments_debts_UserId_DebtId" FOREIGN KEY ("UserId", "DebtId") REFERENCES budgee.debts ("UserId", "Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_planned_payments_obligations_UserId_ObligationId" FOREIGN KEY ("UserId", "ObligationId") REFERENCES budgee.obligations ("UserId", "Id") ON DELETE RESTRICT
);

CREATE INDEX "IX_planned_payments_UserId" ON budgee.planned_payments ("UserId");

CREATE INDEX "IX_planned_payments_UserId_DebtId" ON budgee.planned_payments ("UserId", "DebtId");

CREATE INDEX "IX_planned_payments_UserId_ObligationId" ON budgee.planned_payments ("UserId", "ObligationId");

ALTER TABLE budgee.planned_payments ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.planned_payments FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.planned_payments USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.planned_payments FROM PUBLIC;

DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.planned_payments TO budgee_api; END IF; END $$;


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
                                DELETE FROM budgee.mfa_challenges WHERE "UserId" = tenant;
                                DELETE FROM budgee.auth_sessions WHERE "UserId" = tenant;
                                DELETE FROM budgee.user_security WHERE "UserId" = tenant;
                                UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                                    "CompletedAt" = now() WHERE "UserId" = tenant;
                            END $$;

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261206153654_BG65PlannedPayments', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261206153654_BG65PlannedPayments'
     OR to_regclass('budgee.planned_payments') IS NULL
     OR NOT (SELECT relrowsecurity AND relforcerowsecurity FROM pg_class WHERE oid = 'budgee.planned_payments'::regclass)
     OR position('planned_payments' in pg_get_functiondef('budgee.finish_account_deletion(uuid)'::regprocedure)) = 0
     OR (EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api')
         AND (NOT has_table_privilege('budgee_api', 'budgee.planned_payments', 'SELECT,INSERT,UPDATE')
              OR has_table_privilege('budgee_api', 'budgee.planned_payments', 'DELETE')
              OR has_table_privilege('budgee_api', 'budgee.planned_payments', 'TRUNCATE'))) THEN
    RAISE EXCEPTION 'BG-65 migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
