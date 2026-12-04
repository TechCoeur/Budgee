-- Staging-Budgee only. Run after BG40/BG41 and before deploying PR #20.
-- Allows an automatically created CreditCard debt to start without a minimum payment.
-- No existing debt or card rows are changed. Run once as schema owner in Supabase SQL Editor.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));

DO $preflight$
BEGIN
    IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory")
        IS DISTINCT FROM '20261204130100_BG41CreditLimit'
       OR to_regclass('budgee.debts') IS NULL
       OR NOT EXISTS (
           SELECT 1 FROM pg_constraint c
           JOIN pg_class t ON t.oid = c.conrelid
           JOIN pg_namespace n ON n.oid = t.relnamespace
           WHERE n.nspname = 'budgee' AND t.relname = 'debts'
             AND c.conname = 'debt_amounts'
             AND pg_get_constraintdef(c.oid) LIKE '%"MinimumMinor" > 0%'
       )
    THEN
        RAISE EXCEPTION 'Credit card debt migration preflight failed; no changes applied';
    END IF;
END $preflight$;

ALTER TABLE budgee.debts DROP CONSTRAINT debt_amounts;
ALTER TABLE budgee.debts ADD CONSTRAINT debt_amounts CHECK (
    "BalanceMinor" >= 0
    AND ("MinimumMinor" > 0 OR "Type" = 'CreditCard' AND "MinimumMinor" = 0)
    AND ("AnnualRateBps" IS NULL OR "AnnualRateBps" >= 0)
);
INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261204170000_BG40CardCreatesDebt', '10.0.12');

DO $verify$
BEGIN
    IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory")
        IS DISTINCT FROM '20261204170000_BG40CardCreatesDebt'
       OR NOT EXISTS (
           SELECT 1 FROM pg_constraint c
           JOIN pg_class t ON t.oid = c.conrelid
           JOIN pg_namespace n ON n.oid = t.relnamespace
           WHERE n.nspname = 'budgee' AND t.relname = 'debts'
             AND c.conname = 'debt_amounts'
             AND pg_get_constraintdef(c.oid) LIKE '%"MinimumMinor" = 0%'
       )
    THEN
        RAISE EXCEPTION 'Credit card debt migration verification failed; rolled back';
    END IF;
END $verify$;
COMMIT;
