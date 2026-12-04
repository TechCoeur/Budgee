-- Staging-Budgee only. BG-56 debt payment references and receipts. Run once as the schema owner in the
-- Supabase SQL Editor BEFORE deploying the API build with debt payment recording. Generated from EF migration
-- 20261205140000_BG56DebtPaymentEvidence. Preflight stops without changes unless BG-55
-- (20261205130000_BG55PaydayIntervals) is the latest applied migration. One transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205130000_BG55PaydayIntervals'
     OR to_regclass('budgee.payment_receipts') IS NOT NULL
     OR EXISTS (SELECT FROM information_schema.columns WHERE table_schema = 'budgee' AND table_name = 'payments'
                AND column_name IN ('Reference', 'HasReceipt')) THEN
    RAISE EXCEPTION 'BG-56 migration preflight failed; no changes applied';
  END IF;
END $preflight$;

ALTER TABLE budgee.payments ADD "HasReceipt" boolean NOT NULL DEFAULT FALSE;

ALTER TABLE budgee.payments ADD "Reference" character varying(100);

CREATE TABLE budgee.payment_receipts (
    "Id" uuid NOT NULL,
    "PaymentId" uuid NOT NULL,
    "ContentType" character varying(20) NOT NULL,
    "FileName" character varying(100) NOT NULL,
    "Data" bytea NOT NULL,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_payment_receipts" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_payment_receipts_UserId_Id" UNIQUE ("UserId", "Id"),
    CONSTRAINT payment_receipt_size CHECK (octet_length("Data") BETWEEN 1 AND 2000000),
    CONSTRAINT "FK_payment_receipts_payments_UserId_PaymentId" FOREIGN KEY ("UserId", "PaymentId") REFERENCES budgee.payments ("UserId", "Id") ON DELETE CASCADE
);

CREATE INDEX "IX_payment_receipts_UserId" ON budgee.payment_receipts ("UserId");

CREATE UNIQUE INDEX "IX_payment_receipts_UserId_PaymentId" ON budgee.payment_receipts ("UserId", "PaymentId");

ALTER TABLE budgee.payment_receipts ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.payment_receipts FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.payment_receipts USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.payment_receipts FROM PUBLIC;

DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT ON budgee.payment_receipts TO budgee_api; END IF; END $$;

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261205140000_BG56DebtPaymentEvidence', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261205140000_BG56DebtPaymentEvidence'
     OR (SELECT count(*) FROM information_schema.columns WHERE table_schema = 'budgee' AND table_name = 'payments'
         AND column_name IN ('Reference', 'HasReceipt')) <> 2
     OR NOT EXISTS (SELECT FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'budgee' AND c.relname = 'payment_receipts' AND c.relrowsecurity AND c.relforcerowsecurity)
     OR (SELECT count(*) FROM pg_policies WHERE schemaname = 'budgee' AND tablename = 'payment_receipts'
         AND policyname = 'tenant_isolation') <> 1
     OR (EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api')
         AND (NOT has_table_privilege('budgee_api', 'budgee.payment_receipts', 'SELECT')
              OR NOT has_table_privilege('budgee_api', 'budgee.payment_receipts', 'INSERT')
              OR has_table_privilege('budgee_api', 'budgee.payment_receipts', 'UPDATE,DELETE,TRUNCATE'))) THEN
    RAISE EXCEPTION 'BG-56 migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;
