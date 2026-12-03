START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.wallets DROP CONSTRAINT wallet_amounts;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.debts DROP CONSTRAINT debt_amounts;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.payments ADD "ActualOn" date NOT NULL DEFAULT DATE '-infinity';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.payments ADD "AllocationUnknown" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.payments ADD "FeesMinor" bigint;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.payments ADD "InterestMinor" bigint;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.payments ADD "PrincipalMinor" bigint;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.payments ADD "Reason" character varying(200) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.obligations ADD "Category" character varying(100) NOT NULL DEFAULT 'Other';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.obligations ADD "IsCancelled" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.obligations ADD "IsVariable" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.obligations ADD "OriginalEstimateMinor" bigint;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.debts ALTER COLUMN "AnnualRateBps" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.debts ADD "Frequency" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.debts ADD "NextDueOn" date NOT NULL DEFAULT DATE '-infinity';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.debts ADD "Type" character varying(100) NOT NULL DEFAULT 'Other';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    CREATE TABLE budgee.debt_balance_corrections (
        "Id" uuid NOT NULL,
        "DebtId" uuid NOT NULL,
        "PreviousBalanceMinor" bigint NOT NULL,
        "NewBalanceMinor" bigint NOT NULL,
        "Reason" character varying(100) NOT NULL,
        "ConfirmedAt" timestamp with time zone NOT NULL,
        "UserId" uuid NOT NULL,
        CONSTRAINT "PK_debt_balance_corrections" PRIMARY KEY ("Id"),
        CONSTRAINT "AK_debt_balance_corrections_UserId_Id" UNIQUE ("UserId", "Id"),
        CONSTRAINT debt_balance_correction_amounts CHECK ("PreviousBalanceMinor" >= 0 AND "NewBalanceMinor" >= 0),
        CONSTRAINT "FK_debt_balance_corrections_debts_UserId_DebtId" FOREIGN KEY ("UserId", "DebtId") REFERENCES budgee.debts ("UserId", "Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    CREATE TABLE budgee.payment_corrections (
        "Id" uuid NOT NULL,
        "OriginalPaymentId" uuid NOT NULL,
        "Kind" integer NOT NULL,
        "AmountMinor" bigint NOT NULL,
        "PrincipalMinor" bigint,
        "Reason" character varying(100) NOT NULL,
        "ConfirmedAt" timestamp with time zone NOT NULL,
        "UserId" uuid NOT NULL,
        CONSTRAINT "PK_payment_corrections" PRIMARY KEY ("Id"),
        CONSTRAINT "AK_payment_corrections_UserId_Id" UNIQUE ("UserId", "Id"),
        CONSTRAINT payment_correction_amounts CHECK ("AmountMinor" > 0 AND ("PrincipalMinor" IS NULL OR ("PrincipalMinor" >= 0 AND "PrincipalMinor" <= "AmountMinor"))),
        CONSTRAINT "FK_payment_corrections_payments_UserId_OriginalPaymentId" FOREIGN KEY ("UserId", "OriginalPaymentId") REFERENCES budgee.payments ("UserId", "Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.wallets ADD CONSTRAINT wallet_amounts CHECK ("AvailableMinor" >= -1000000000000 AND "AvailableMinor" <= 1000000000000 AND "BufferMinor" >= 0 AND "PlannedSavingsMinor" >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.payments ADD CONSTRAINT payment_allocation CHECK (("PrincipalMinor" IS NULL OR "PrincipalMinor" >= 0) AND ("InterestMinor" IS NULL OR "InterestMinor" >= 0) AND ("FeesMinor" IS NULL OR "FeesMinor" >= 0));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.debts ADD CONSTRAINT debt_amounts CHECK ("BalanceMinor" >= 0 AND "MinimumMinor" > 0 AND ("AnnualRateBps" IS NULL OR "AnnualRateBps" >= 0));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    CREATE INDEX "IX_debt_balance_corrections_UserId" ON budgee.debt_balance_corrections ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    CREATE INDEX "IX_debt_balance_corrections_UserId_DebtId" ON budgee.debt_balance_corrections ("UserId", "DebtId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    CREATE INDEX "IX_payment_corrections_UserId" ON budgee.payment_corrections ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    CREATE INDEX "IX_payment_corrections_UserId_OriginalPaymentId" ON budgee.payment_corrections ("UserId", "OriginalPaymentId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.payments NO FORCE ROW LEVEL SECURITY; ALTER TABLE budgee.debts NO FORCE ROW LEVEL SECURITY; ALTER TABLE budgee.obligations NO FORCE ROW LEVEL SECURITY;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    UPDATE budgee.payments SET "ActualOn" = ("ConfirmedAt" AT TIME ZONE 'Asia/Manila')::date WHERE "ActualOn" = '-infinity'::date;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    UPDATE budgee.debts d SET "NextDueOn" = (SELECT min(o."DueOn") FROM budgee.obligations o WHERE o."UserId" = d."UserId" AND o."DebtId" = d."Id") WHERE "NextDueOn" = '-infinity'::date;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.payments FORCE ROW LEVEL SECURITY; ALTER TABLE budgee.debts FORCE ROW LEVEL SECURITY; ALTER TABLE budgee.obligations FORCE ROW LEVEL SECURITY;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.payment_corrections ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.payment_corrections FORCE ROW LEVEL SECURITY;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    CREATE POLICY tenant_isolation ON budgee.payment_corrections USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    REVOKE ALL ON budgee.payment_corrections FROM PUBLIC;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT ON budgee.payment_corrections TO budgee_api; END IF; END $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    ALTER TABLE budgee.debt_balance_corrections ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.debt_balance_corrections FORCE ROW LEVEL SECURITY;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    CREATE POLICY tenant_isolation ON budgee.debt_balance_corrections USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    REVOKE ALL ON budgee.debt_balance_corrections FROM PUBLIC;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT ON budgee.debt_balance_corrections TO budgee_api; END IF; END $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_FinancialRecordsRelease1') THEN
    INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261115180000_FinancialRecordsRelease1', '10.0.12');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    CREATE TABLE budgee.savings_goals (
        "Id" uuid NOT NULL,
        "Name" character varying(100) NOT NULL,
        "TargetMinor" bigint NOT NULL,
        "TargetOn" date,
        "PlannedMinor" bigint NOT NULL,
        "Status" integer NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UserId" uuid NOT NULL,
        CONSTRAINT "PK_savings_goals" PRIMARY KEY ("Id"),
        CONSTRAINT "AK_savings_goals_UserId_Id" UNIQUE ("UserId", "Id"),
        CONSTRAINT savings_goal_amounts CHECK ("TargetMinor" > 0 AND "PlannedMinor" >= 0 AND "PlannedMinor" <= "TargetMinor")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    CREATE TABLE budgee.savings_contributions (
        "Id" uuid NOT NULL,
        "GoalId" uuid NOT NULL,
        "AmountMinor" bigint NOT NULL,
        "PlannedConsumedMinor" bigint NOT NULL,
        "OriginalContributionId" uuid,
        "Reason" character varying(300) NOT NULL,
        "ConfirmedAt" timestamp with time zone NOT NULL,
        "UserId" uuid NOT NULL,
        CONSTRAINT "PK_savings_contributions" PRIMARY KEY ("Id"),
        CONSTRAINT "AK_savings_contributions_UserId_Id" UNIQUE ("UserId", "Id"),
        CONSTRAINT savings_contribution_amounts CHECK ("AmountMinor" <> 0 AND "PlannedConsumedMinor" >= 0 AND "PlannedConsumedMinor" <= abs("AmountMinor")),
        CONSTRAINT "FK_savings_contributions_savings_contributions_UserId_Original~" FOREIGN KEY ("UserId", "OriginalContributionId") REFERENCES budgee.savings_contributions ("UserId", "Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_savings_contributions_savings_goals_UserId_GoalId" FOREIGN KEY ("UserId", "GoalId") REFERENCES budgee.savings_goals ("UserId", "Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    CREATE INDEX "IX_savings_contributions_UserId" ON budgee.savings_contributions ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    CREATE INDEX "IX_savings_contributions_UserId_GoalId" ON budgee.savings_contributions ("UserId", "GoalId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    CREATE INDEX "IX_savings_contributions_UserId_OriginalContributionId" ON budgee.savings_contributions ("UserId", "OriginalContributionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    CREATE INDEX "IX_savings_goals_UserId" ON budgee.savings_goals ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    ALTER TABLE budgee.savings_goals ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.savings_goals FORCE ROW LEVEL SECURITY;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    CREATE POLICY tenant_isolation ON budgee.savings_goals USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    REVOKE ALL ON budgee.savings_goals FROM PUBLIC;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    ALTER TABLE budgee.savings_contributions ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.savings_contributions FORCE ROW LEVEL SECURITY;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    CREATE POLICY tenant_isolation ON budgee.savings_contributions USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    REVOKE ALL ON budgee.savings_contributions FROM PUBLIC;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.savings_goals TO budgee_api; GRANT SELECT, INSERT ON budgee.savings_contributions TO budgee_api; END IF; END $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM budgee."__EFMigrationsHistory" WHERE "MigrationId" = '20261203134051_BG28SavingsGoals') THEN
    INSERT INTO budgee."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261203134051_BG28SavingsGoals', '10.0.12');
    END IF;
END $EF$;
COMMIT;

