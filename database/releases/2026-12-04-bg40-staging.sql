-- Targeted staging release after 20261204100000_BG29AccountPrivacy.
-- Generated from EF migrations BG40Cards and BG41CreditLimit; no credentials or seed data.
-- Run as schema owner in Staging-Budgee only. The preflight prevents replay.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));
DO $preflight$
BEGIN
    IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory")
        IS DISTINCT FROM '20261204100000_BG29AccountPrivacy'
       OR to_regclass('budgee.cards') IS NOT NULL
       OR to_regclass('budgee.card_entries') IS NOT NULL
       OR to_regclass('budgee.account_deletion_jobs') IS NULL
    THEN
        RAISE EXCEPTION 'Card release preflight failed: migration state changed; no changes applied';
    END IF;
END $preflight$;

CREATE TABLE budgee.cards (
    "Id" uuid NOT NULL,
    "Name" character varying(100) NOT NULL,
    "Institution" character varying(100) NOT NULL,
    "LastFour" character varying(4),
    "Kind" integer NOT NULL,
    "DebtId" uuid,
    "Period" integer NOT NULL,
    "CutoffDay" integer,
    "DueDay" integer,
    "CapMinor" bigint NOT NULL,
    "WarningPercent" integer NOT NULL,
    "AlertsEnabled" boolean NOT NULL,
    "UpdatedAt" timestamp with time zone NOT NULL,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_cards" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_cards_UserId_Id" UNIQUE ("UserId", "Id"),
    CONSTRAINT card_guardrails CHECK ("CapMinor" > 0 AND "WarningPercent" BETWEEN 1 AND 99 AND ("CutoffDay" IS NULL OR "CutoffDay" BETWEEN 1 AND 31) AND ("DueDay" IS NULL OR "DueDay" BETWEEN 1 AND 31)),
    CONSTRAINT "FK_cards_debts_UserId_DebtId" FOREIGN KEY ("UserId", "DebtId") REFERENCES budgee.debts ("UserId", "Id") ON DELETE RESTRICT
);

CREATE TABLE budgee.card_entries (
    "Id" uuid NOT NULL,
    "CardId" uuid NOT NULL,
    "Kind" integer NOT NULL,
    "OriginalEntryId" uuid,
    "PaymentId" uuid,
    "AmountMinor" bigint NOT NULL,
    "ActualOn" date NOT NULL,
    "Note" character varying(300) NOT NULL,
    "ConfirmedAt" timestamp with time zone NOT NULL,
    "UserId" uuid NOT NULL,
    CONSTRAINT "PK_card_entries" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_card_entries_UserId_Id" UNIQUE ("UserId", "Id"),
    CONSTRAINT card_entry_amount CHECK ("AmountMinor" > 0),
    CONSTRAINT "FK_card_entries_card_entries_UserId_OriginalEntryId" FOREIGN KEY ("UserId", "OriginalEntryId") REFERENCES budgee.card_entries ("UserId", "Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_card_entries_cards_UserId_CardId" FOREIGN KEY ("UserId", "CardId") REFERENCES budgee.cards ("UserId", "Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_card_entries_payments_UserId_PaymentId" FOREIGN KEY ("UserId", "PaymentId") REFERENCES budgee.payments ("UserId", "Id") ON DELETE RESTRICT
);

CREATE INDEX "IX_card_entries_UserId" ON budgee.card_entries ("UserId");

CREATE INDEX "IX_card_entries_UserId_CardId_ActualOn" ON budgee.card_entries ("UserId", "CardId", "ActualOn");

CREATE INDEX "IX_card_entries_UserId_OriginalEntryId" ON budgee.card_entries ("UserId", "OriginalEntryId");

CREATE UNIQUE INDEX "IX_card_entries_UserId_PaymentId" ON budgee.card_entries ("UserId", "PaymentId");

CREATE INDEX "IX_cards_UserId" ON budgee.cards ("UserId");

CREATE UNIQUE INDEX "IX_cards_UserId_DebtId" ON budgee.cards ("UserId", "DebtId");

ALTER TABLE budgee.cards ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.cards FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.cards USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.cards FROM PUBLIC;

ALTER TABLE budgee.card_entries ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.card_entries FORCE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation ON budgee.card_entries USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));

REVOKE ALL ON budgee.card_entries FROM PUBLIC;

DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.cards TO budgee_api; GRANT SELECT, INSERT ON budgee.card_entries TO budgee_api; END IF; END $$;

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
                DELETE FROM budgee.wallets WHERE "UserId" = tenant;
                DELETE FROM budgee.privacy_consents WHERE "UserId" = tenant;
                UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                    "CompletedAt" = now() WHERE "UserId" = tenant;
            END $$;

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261204130000_BG40Cards', '10.0.12');

ALTER TABLE budgee.cards DROP CONSTRAINT card_guardrails;

ALTER TABLE budgee.cards ADD "CreditLimitMinor" bigint;

ALTER TABLE budgee.cards ADD CONSTRAINT card_guardrails CHECK ("CapMinor" > 0 AND ("CreditLimitMinor" IS NULL OR "CreditLimitMinor" > 0) AND "WarningPercent" BETWEEN 1 AND 99 AND ("CutoffDay" IS NULL OR "CutoffDay" BETWEEN 1 AND 31) AND ("DueDay" IS NULL OR "DueDay" BETWEEN 1 AND 31));

INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261204130100_BG41CreditLimit', '10.0.12');
DO $verify$
BEGIN
    IF (SELECT max("MigrationId") FROM budgee."__EFMigrationsHistory")
        IS DISTINCT FROM '20261204130100_BG41CreditLimit'
       OR NOT EXISTS (SELECT 1 FROM pg_class WHERE oid = 'budgee.cards'::regclass
                     AND relrowsecurity AND relforcerowsecurity)
       OR NOT EXISTS (SELECT 1 FROM pg_class WHERE oid = 'budgee.card_entries'::regclass
                     AND relrowsecurity AND relforcerowsecurity)
       OR (SELECT count(*) FROM pg_policies WHERE schemaname = 'budgee'
           AND tablename = 'cards' AND policyname = 'tenant_isolation') <> 1
       OR (SELECT count(*) FROM pg_policies WHERE schemaname = 'budgee'
           AND tablename = 'card_entries' AND policyname = 'tenant_isolation') <> 1
       OR NOT has_table_privilege('budgee_api', 'budgee.cards', 'SELECT')
       OR NOT has_table_privilege('budgee_api', 'budgee.cards', 'INSERT')
       OR NOT has_table_privilege('budgee_api', 'budgee.cards', 'UPDATE')
       OR has_table_privilege('budgee_api', 'budgee.cards', 'DELETE,TRUNCATE')
       OR NOT has_table_privilege('budgee_api', 'budgee.card_entries', 'SELECT')
       OR NOT has_table_privilege('budgee_api', 'budgee.card_entries', 'INSERT')
       OR has_table_privilege('budgee_api', 'budgee.card_entries', 'UPDATE,DELETE,TRUNCATE')
       OR has_function_privilege('budgee_api', 'budgee.finish_account_deletion(uuid)', 'EXECUTE')
    THEN
        RAISE EXCEPTION 'Card release verification failed; transaction rolled back';
    END IF;
END $verify$;
COMMIT;
