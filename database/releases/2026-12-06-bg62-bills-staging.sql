-- Staging-Budgee only. BG-62 Bills & Obligations. Run once as the schema owner in the Supabase SQL Editor,
-- AFTER the BG-63 staging SQL and BEFORE deploying the API build with BG-62. Generated from EF migration
-- 20261206153032_BG62Bills. Preflight stops without changes unless BG-63
-- (20261206152420_BG63DebtEndOfTerm) is the latest applied migration. One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261206152420_BG63DebtEndOfTerm'
     OR EXISTS (SELECT FROM information_schema.columns WHERE table_schema = 'budgee' AND table_name = 'obligations'
                AND column_name = 'IsBill') THEN
    RAISE EXCEPTION 'BG-62 migration preflight failed; no changes applied';
  END IF;
END $preflight$;

-- Existing expenses stay expenses; only new entries made on the Bills screen are bills.
ALTER TABLE budgee.obligations ADD "IsBill" boolean NOT NULL DEFAULT FALSE;

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261206153032_BG62Bills', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261206153032_BG62Bills'
     OR NOT EXISTS (SELECT FROM information_schema.columns WHERE table_schema = 'budgee' AND table_name = 'obligations'
                    AND column_name = 'IsBill' AND data_type = 'boolean' AND is_nullable = 'NO' AND column_default = 'false') THEN
    RAISE EXCEPTION 'BG-62 migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
