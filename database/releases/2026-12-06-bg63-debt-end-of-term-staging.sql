-- Staging-Budgee only. BG-63 loan/debt end date and end-of-term fee. Run once as the schema owner in the
-- Supabase SQL Editor BEFORE deploying the API build with BG-63. Generated from EF migration
-- 20261206152420_BG63DebtEndOfTerm. Preflight stops without changes unless the app PIN migration
-- (20261205160000_SecurityAppPin) is the latest applied migration. One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205160000_SecurityAppPin'
     OR EXISTS (SELECT FROM information_schema.columns WHERE table_schema = 'budgee' AND table_name = 'debts'
                AND column_name IN ('EndsOn', 'EndFeeMinor', 'EndFeeLabel', 'EndFeeReplacesLast')) THEN
    RAISE EXCEPTION 'BG-63 migration preflight failed; no changes applied';
  END IF;
END $preflight$;

-- Existing debts have no end date or end-of-term fee, so nothing changes for them.
ALTER TABLE budgee.debts ADD "EndFeeLabel" character varying(40);
ALTER TABLE budgee.debts ADD "EndFeeMinor" bigint;
ALTER TABLE budgee.debts ADD "EndFeeReplacesLast" boolean NOT NULL DEFAULT FALSE;
ALTER TABLE budgee.debts ADD "EndsOn" date;
ALTER TABLE budgee.debts ADD CONSTRAINT debt_end_of_term CHECK ("EndFeeMinor" IS NULL OR ("EndFeeMinor" > 0 AND "EndsOn" IS NOT NULL));

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261206152420_BG63DebtEndOfTerm', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261206152420_BG63DebtEndOfTerm'
     OR (SELECT count(*) FROM information_schema.columns WHERE table_schema = 'budgee' AND table_name = 'debts'
         AND column_name IN ('EndsOn', 'EndFeeMinor', 'EndFeeLabel', 'EndFeeReplacesLast')) <> 4
     OR NOT EXISTS (SELECT FROM pg_constraint WHERE conname = 'debt_end_of_term'
                    AND conrelid = 'budgee.debts'::regclass) THEN
    RAISE EXCEPTION 'BG-63 migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
