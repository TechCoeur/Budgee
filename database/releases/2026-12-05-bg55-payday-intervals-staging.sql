-- Staging-Budgee only. BG-55 payday intervals. Run once as the schema owner in the Supabase SQL Editor
-- BEFORE deploying the API build with payday grouping. Generated from EF migration
-- 20261205130000_BG55PaydayIntervals. Preflight stops without changes unless BG-38
-- (20261205120000_BG38Milestones) is the latest applied migration. One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205120000_BG38Milestones'
     OR EXISTS (SELECT FROM information_schema.columns
                WHERE table_schema = 'budgee' AND table_name = 'income_events' AND column_name = 'IsPayday') THEN
    RAISE EXCEPTION 'BG-55 migration preflight failed; no changes applied';
  END IF;
END $preflight$;

-- Existing income keeps its current meaning: every recorded income event was a payday.
ALTER TABLE budgee.income_events ADD "IsPayday" boolean NOT NULL DEFAULT TRUE;

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261205130000_BG55PaydayIntervals', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205130000_BG55PaydayIntervals'
     OR NOT EXISTS (SELECT FROM information_schema.columns
                    WHERE table_schema = 'budgee' AND table_name = 'income_events' AND column_name = 'IsPayday'
                      AND data_type = 'boolean' AND is_nullable = 'NO' AND column_default = 'true') THEN
    RAISE EXCEPTION 'BG-55 migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
