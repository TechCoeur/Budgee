-- Staging-Budgee only. Run once as schema owner in Supabase SQL Editor before deploying the card activity API.
-- Requires the card debt migration (20261204170000) already applied.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261204170000_BG40CardCreatesDebt'
     OR to_regclass('budgee.card_entries') IS NULL THEN
    RAISE EXCEPTION 'Card activity migration preflight failed; no changes applied';
  END IF;
END $preflight$;
ALTER TABLE budgee.card_entries ADD "ExpectedInterestMinor" bigint;

ALTER TABLE budgee.card_entries ADD "ExpectedInterestRateBps" integer;

ALTER TABLE budgee.card_entries ADD "HasApprovalSlip" boolean NOT NULL DEFAULT FALSE;

ALTER TABLE budgee.card_entries ADD "InstallmentMonths" integer;

ALTER TABLE budgee.card_entries ADD "ItemReference" character varying(100);

ALTER TABLE budgee.card_entries ADD "Merchant" character varying(100);

ALTER TABLE budgee.card_entries ADD "PaymentPlan" integer NOT NULL DEFAULT 0;

CREATE TABLE budgee.card_entry_attachments (
    "Id" uuid NOT NULL,
    "CardEntryId" uuid NOT NULL,
    "ContentType" character varying(20) NOT NULL,
    "FileName" character varying(100) NOT NULL,
    "Data" bytea NOT NULL,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_card_entry_attachments" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_card_entry_attachments_UserId_Id" UNIQUE ("UserId", "Id"),
    CONSTRAINT card_slip_size CHECK (octet_length("Data") BETWEEN 1 AND 2000000),
    CONSTRAINT "FK_card_entry_attachments_card_entries_UserId_CardEntryId" FOREIGN KEY ("UserId", "CardEntryId") REFERENCES budgee.card_entries ("UserId", "Id") ON DELETE CASCADE
);

CREATE INDEX "IX_card_entry_attachments_UserId" ON budgee.card_entry_attachments ("UserId");

CREATE UNIQUE INDEX "IX_card_entry_attachments_UserId_CardEntryId" ON budgee.card_entry_attachments ("UserId", "CardEntryId");

ALTER TABLE budgee.card_entry_attachments ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.card_entry_attachments FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.card_entry_attachments USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.card_entry_attachments FROM PUBLIC;

DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT ON budgee.card_entry_attachments TO budgee_api; END IF; END $$;

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261204180000_BG40CardActivityDetails', '10.0.12');

DO $verify$ BEGIN
  IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory") IS DISTINCT FROM '20261204180000_BG40CardActivityDetails'
     OR to_regclass('budgee.card_entry_attachments') IS NULL THEN
    RAISE EXCEPTION 'Card activity migration verification failed; rolled back';
  END IF;
END $verify$;
COMMIT;

